const { test } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { JSDOM } = require("jsdom");
const web = path.resolve(__dirname, "../../src/Ameli.Web");
const wait = async condition => { for (let i = 0; i < 150; i++) { if (condition()) return; await new Promise(r => setTimeout(r, 5)); } throw new Error("DOM condition not reached"); };
const emptyReport = () => ({
  snapshotId: "snapshot-1", updatedAtUtc: "2026-12-01T18:00:00Z", lastTransactionAtUtc: null,
  filters: { dateFrom: "2026-12-01", dateTo: "2026-12-01", previousFrom: "2026-11-30", previousTo: "2026-11-30", channel: "", orderStatus: "", segment: "", categoryId: null, categoryName: "Todas", species: "", compareSpecies: false },
  dashboard: { current: { sales: 0, orders: 0, averageTicket: 0, units: 0 }, previous: { sales: 0, orders: 0, averageTicket: 0, units: 0 }, salesChangePercent: null, days: [], message: "Sin ventas para el periodo" },
  purchases: { customers: 0, newCustomers: 0, returningCustomers: 0, frequency: 0, spending: 0, averageCustomerSpending: 0, recurrencePercent: 0, cohorts: [], products: [], message: "Sin coincidencias para los filtros seleccionados." },
  trends: [], inventory: [], categories: [{ id: "category-1", name: "Ropa" }], minimumTrendSamples: 5, accuracyTargetPercent: 85, recommendationMetricsAvailable: true, hasLegacyProductDimensions: false, methodology: "Método de prueba"
});
const json = (body, status = 200) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
async function setup(name, respond) {
  const html = fs.readFileSync(path.join(web, `Components/Pages/${name}.razor`), "utf8").replace(/^@.*$/gm, "").replace(/<AntiforgeryToken\s*\/>/g, '<input type="hidden" name="__RequestVerificationToken" value="csrf-test" />');
  const dom = new JSDOM(html, { url: "https://ameli.test/", runScripts: "outside-only", pretendToBeVisual: true });
  const calls = [], timers = [], downloads = [];
  dom.window.setInterval = fn => { timers.push(fn); return timers.length; };
  dom.window.clearInterval = () => {};
  dom.window.URL.createObjectURL = blob => { downloads.push(blob); return "blob:download"; };
  dom.window.URL.revokeObjectURL = () => {};
  dom.window.HTMLAnchorElement.prototype.click = function () { downloads.push(this.download); };
  dom.window.ameliShop = { createCartForm: () => dom.window.document.createElement("form") };
  dom.window.fetch = async (url, init) => { const call = { url, ...init, body: init.body ? JSON.parse(init.body) : null }; calls.push(call); return respond(call, calls.length); };
  dom.window.eval(fs.readFileSync(path.join(web, `wwwroot/js/${name === "Analytics" ? "analytics" : "recommendations"}.js`), "utf8"));
  await new Promise(r => dom.window.document.addEventListener("DOMContentLoaded", r, { once: true }));
  return { dom, d: dom.window.document, calls, timers, downloads, input: name => dom.window.document.querySelector(`[name="${name}"]`), submit: () => dom.window.document.querySelector("#analytics-filters").dispatchEvent(new dom.window.Event("submit", { bubbles: true, cancelable: true })) };
}
function filtered(call, data = emptyReport()) {
  const params = new URL(call.url, "https://ameli.test").searchParams;
  ["DateFrom", "DateTo", "Channel", "OrderStatus", "Segment", "CategoryId", "Species"].forEach(k => { if (params.has(k)) data.filters[k[0].toLowerCase() + k.slice(1)] = params.get(k); });
  data.filters.compareSpecies = params.get("CompareSpecies") === "true";
  if (data.filters.categoryId) data.filters.categoryName = "Ropa";
  return data;
}

test("ABI001: empty dashboard has zero values and no fabricated sales chart", async () => {
  const h = await setup("Analytics", call => json(filtered(call)));
  try { await wait(() => h.d.querySelectorAll(".analytics-kpi").length > 0); assert.match(h.d.getElementById("analytics-sales").textContent, /Sin ventas para el periodo/); assert.equal(h.d.querySelectorAll("#analytics-sales canvas, #analytics-sales progress, #analytics-sales tbody").length, 0); assert.equal(h.input("DateFrom").value, "2026-12-01"); assert.match(h.d.getElementById("analytics-updated").textContent, /Costa Rica/); assert.equal(h.d.querySelector('[data-export-format="xlsx"]').disabled, false); } finally { h.dom.window.close(); }
});
test("ABI006: invalid date range does not execute a query and preserves inputs", async () => {
  const h = await setup("Analytics", call => json(filtered(call)));
  try { await wait(() => h.input("DateFrom").value); const count = h.calls.length; h.input("DateFrom").value = "2026-12-02"; h.input("DateTo").value = "2026-12-01"; h.submit(); assert.equal(h.calls.length, count); assert.match(h.d.getElementById("analytics-feedback").textContent, /fecha final/); assert.equal(h.input("DateFrom").value, "2026-12-02"); } finally { h.dom.window.close(); }
});
test("ABI006: all filters reach the API; clear resets the whole report to today", async () => {
  const h = await setup("Analytics", call => json(filtered(call)));
  try {
    await wait(() => h.input("DateFrom").value); h.input("DateFrom").value = "2026-11-01"; h.input("DateTo").value = "2026-11-30"; h.input("Channel").value = "Android"; h.input("OrderStatus").value = "Entregado"; h.input("CategoryId").value = "category-1"; h.input("Segment").value = "returning";
    h.submit(); await wait(() => h.d.getElementById("analytics-active-filters").textContent.includes("Android"));
    assert.match(h.calls.at(-1).url, /Channel=Android/); assert.match(h.calls.at(-1).url, /CategoryId=category-1/); assert.match(h.calls.at(-1).url, /OrderStatus=Entregado/); assert.match(h.calls.at(-1).url, /Segment=returning/);
    h.d.getElementById("analytics-clear").click(); await wait(() => h.input("DateFrom").value === "2026-12-01" && h.input("Channel").value === ""); assert.equal(h.calls.at(-1).url, "/account/analytics/report"); assert.equal(h.input("CategoryId").value, ""); assert.equal(h.input("OrderStatus").value, "");
  } finally { h.dom.window.close(); }
});
test("ABI001: automatic refresh replaces metrics and reports exact last successful timestamp on failure", async () => {
  let round = 0, fail = false;
  const h = await setup("Analytics", call => { if (fail) return json({ message: "Servicio temporalmente no disponible" }, 503); const data = filtered(call); data.dashboard.current.orders = round++; data.dashboard.current.sales = data.dashboard.current.orders * 1000; return json(data); });
  try { await wait(() => h.input("DateFrom").value); h.timers[0](); await wait(() => h.d.querySelectorAll("#analytics-sales .analytics-kpi strong")[1].textContent === "1"); fail = true; h.timers[0](); await wait(() => h.d.getElementById("analytics-updated").textContent.includes("Últimos datos disponibles")); assert.equal(h.d.querySelectorAll("#analytics-sales .analytics-kpi strong")[1].textContent, "1"); assert.match(h.d.getElementById("analytics-updated").textContent, /12:00:00/); assert.equal(h.input("DateFrom").value, "2026-12-01"); } finally { h.dom.window.close(); }
});
test("ABI005: export failure delivers no file; retry uses the visible snapshot and keeps filters", async () => {
  let fail = true;
  const h = await setup("Analytics", call => call.url.endsWith("/export") ? fail ? json({ message: "No se pudo generar el archivo completo" }, 503) : new Response("file-complete", { headers: { "Content-Type": "application/pdf" } }) : json(filtered(call)));
  try { await wait(() => h.input("DateFrom").value); h.input("Channel").value = "Android"; h.submit(); await wait(() => h.d.getElementById("analytics-active-filters").textContent.includes("Android")); const button = h.d.querySelector('[data-export-format="pdf"]'); button.click(); await wait(() => h.d.getElementById("analytics-feedback").textContent.includes("archivo completo")); assert.equal(h.downloads.length, 0); assert.equal(h.input("Channel").value, "Android"); fail = false; button.click(); await wait(() => h.downloads.length > 0); assert.equal(h.calls.at(-1).body.snapshotId, "snapshot-1"); assert.equal(h.calls.at(-1).headers["X-CSRF-TOKEN"], "csrf-test"); assert.equal(h.input("Channel").value, "Android"); } finally { h.dom.window.close(); }
});
test("ABI004: low accuracy blocks order creation until a human acknowledges review; optimum never orders", async () => {
  const data = emptyReport(); data.inventory = [{ productId: "p1", sku: "AML-1", name: "Suéter", risk: "Quiebre", stock: 1, minimumStock: 3, estimatedDemand: 14, horizonDays: 7, validatedAccuracyPercent: 60, confidence: "Baja", requiresHumanReview: true, warning: "Revisión humana obligatoria", suggestedDate: "2026-12-01", suggestedQuantity: 16, observedDays: 28 }, { productId: "p2", name: "Collar", sku: "AML-2", risk: "Óptimo", stock: 20, minimumStock: 2, estimatedDemand: 7, horizonDays: 7, validatedAccuracyPercent: 95, confidence: "Alta", warning: "Orientativo", suggestedDate: "2026-12-10", suggestedQuantity: 0 }];
  const h = await setup("Analytics", call => call.url.endsWith("purchase-drafts") ? json({ id: "draft-1", status: "Borrador para revisión", quantity: 16 }) : json(data));
  try { await wait(() => h.d.querySelector(".analytics-review")); const button = h.d.querySelector("#analytics-inventory button"); assert.equal(button.disabled, true); assert.equal(h.d.querySelectorAll("#analytics-inventory button").length, 1); const check = h.d.querySelector(".analytics-review input"); check.click(); assert.equal(button.disabled, false); button.click(); await wait(() => h.d.getElementById("analytics-inventory").textContent.includes("draft-1")); assert.equal(h.calls.at(-1).body.reviewAcknowledged, true); assert.equal(h.calls.at(-1).body.snapshotId, "snapshot-1"); assert.match(h.d.getElementById("analytics-inventory").textContent, /Sin orden necesaria/); } finally { h.dom.window.close(); }
});
test("ABI003: comparison labels species and preserves each percentage's own base", async () => {
  const data = emptyReport(); data.filters.compareSpecies = true; data.trends = ["Perro", "Gato"].map((species, i) => ({ species, dimension: "Talla", value: "M", units: i ? 1 : 10, salesBase: i ? 1 : 10, salesSharePercent: 100, recommendations: 0, recommendationBase: 0, recommendationSharePercent: 0, previousUnits: 0, previousRecommendations: 0, variationPercent: null, salesSamples: 1, recommendationSamples: 0, insufficientSample: true }));
  const h = await setup("Analytics", () => json(data));
  try { await wait(() => h.d.querySelectorAll("#analytics-trends progress").length === 2); const bars = h.d.querySelectorAll("#analytics-trends progress"); assert.equal(bars[0].max, 10); assert.equal(bars[1].max, 1); assert.match(h.d.getElementById("analytics-trends").textContent, /Muestra insuficiente/); assert.match(h.d.getElementById("analytics-trends").textContent, /Comparación/); h.input("Species").value = "Perro"; h.input("CompareSpecies").checked = true; h.input("CompareSpecies").dispatchEvent(new h.dom.window.Event("change")); assert.equal(h.input("Species").value, ""); } finally { h.dom.window.close(); }
});
test("IAR005: fallback cards are labelled, retry fetches fresh recommendations and removes duplicate alternatives", async () => {
  let retry = false;
  const item = { productId: "product-1", name: "Suéter", icon: "", categoryName: "Ropa", unitPrice: 1000, stockQuantity: 10, suggestedSize: "M", confidence: "Baja", canAddToCart: true, isAvailable: true, contextToken: "token", reason: "Seguro" };
  const h = await setup("Recommendations", call => {
    if (call.url.endsWith("/pets")) return json([{ id: "pet-1", name: "Luna", species: "Perro" }]);
    return json(retry ? { status: "ok", items: [item, item], alternatives: [], message: "IA disponible" } : { status: "fallback", items: [], alternatives: [item, item], message: "Alternativas no personalizadas por IA", actionUrl: "/recomendados", actionLabel: "Reintentar" });
  });
  try { await wait(() => h.d.querySelectorAll(".recomendacion-item").length === 1); assert.match(h.d.getElementById("recommendation-results").textContent, /no personalizada por IA/); assert.doesNotMatch(h.d.getElementById("recommendation-results").textContent, /Por qué se recomienda/); retry = true; [...h.d.getElementById("recommendation-results").querySelectorAll("button")].find(x => x.textContent === "Reintentar").click(); await wait(() => h.d.getElementById("recommendation-results").textContent.includes("Por qué se recomienda")); assert.equal(h.d.querySelectorAll(".recomendacion-item").length, 1); assert.doesNotMatch(h.d.getElementById("recommendation-results").textContent, /no personalizada por IA/); assert.equal(h.calls.filter(x => x.url.includes("/list?")).length, 2); } finally { h.dom.window.close(); }
});
test("IAR005: every missing measure is listed with a link to the pet editor", async () => {
  const h = await setup("Recommendations", call => call.url.endsWith("/pets") ? json([{ id: "pet-1", name: "Luna", species: "Perro" }]) : json({ status: "incomplete_pet", message: "Completa las medidas", missingFields: [{ field: "HeightCm", label: "Altura (cm)" }, { field: "WeightKg", label: "Peso (kg)" }], actionUrl: "/perfil/mascotas/pet-1", actionLabel: "Completar perfil" }));
  try { await wait(() => h.d.getElementById("recommendation-results").textContent.includes("Peso (kg)")); assert.match(h.d.getElementById("recommendation-results").textContent, /Altura \(cm\)/); assert.equal(h.d.querySelector("#recommendation-results a").getAttribute("href"), "/perfil/mascotas/pet-1"); assert.equal(h.d.querySelectorAll(".recomendacion-item").length, 0); } finally { h.dom.window.close(); }
});
