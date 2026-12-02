const { test } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { randomUUID } = require("node:crypto");
const { JSDOM } = require("jsdom");
const web = path.resolve(__dirname, "../../src/Ameli.Web");
const wait = async condition => { for (let i = 0; i < 200; i++) { if (condition()) return; await new Promise(r => setTimeout(r, 5)); } throw new Error("DOM condition not reached"); };
const json = (value, status = 200) => new Response(JSON.stringify(value), { status, headers: { "Content-Type": "application/json" } });
const supplier = () => ({ id: "supplier-1", revision: "supplier-revision", name: "Proveedor original", email: "original@ameli.test", phone: "88887777", address: "Dirección original", contactName: "Contacto original", notes: "Notas", isActive: true });
const product = () => ({ id: "product-1", revision: "product-revision", sku: "AML-001", name: "Suéter", categoryId: "category-1", categoryName: "Ropa", supplierId: "supplier-1", supplierName: "Proveedor original", availableStock: 12, reservedStock: 3, minimumStock: 5, isActive: true, stockLevel: "Sobreinventario", lastMovementAtUtc: "2026-12-01T18:00:00Z" });
const inventory = (items = [product()]) => ({ products: { items, total: items.length, page: 1, pageSize: 20, totalPages: items.length ? 1 : 0 }, categories: [{ id: "category-1", name: "Ropa", isActive: true }], suppliers: [{ id: "supplier-1", name: "Proveedor original", isActive: true }], updatedAtUtc: "2026-12-01T18:00:00Z", message: items.length ? "Disponible excluye reservas." : "No se encontraron existencias para los filtros seleccionados" });
const forecast = () => ({ id: "forecast-1", productId: "product-1", supplierId: "supplier-1", sku: "AML-001", productName: "Suéter", horizonDays: 30, availableStock: 0, minimumStock: 5, estimatedDemand: null, projectedStock: null, suggestedDate: "2026-12-01", suggestedQuantity: 5, confidence: "Baja", isValidated: false, accuracyPercent: null, accuracyTargetPercent: 85, usesMinimumReference: true, hasStockoutAlert: true, requiresHumanReview: true, observedDays: 4, message: "Historial insuficiente. Se usa el stock mínimo.", method: "Estacionalidad semanal y validación histórica.", generatedAtUtc: "2026-12-01T18:00:00Z", purchaseUrl: "/administracion/compras/nueva?prediccion=forecast-1" });
const purchaseOptions = (source = null) => ({ suppliers: [supplier()], products: [{ id: "product-1", supplierId: "supplier-1", sku: "AML-001", name: "Suéter", unitCost: 1000, availableStock: 12 }], today: "2026-12-01", forecast: source });
const purchase = () => ({ id: "purchase-1", revision: "purchase-revision", number: "OC-UNICA", status: "Borrador", expectedDate: "2026-12-05", total: 3000, supplier: supplier(), lines: [{ productId: "product-1", sku: "AML-001", name: "Suéter original", quantity: 3, unitCost: 1000, total: 3000, receivedQuantity: 0 }], createdAtUtc: "2026-12-01T18:00:00Z", updatedAtUtc: "2026-12-01T18:00:00Z", createdByName: "Administradora", cancellationReason: "" });
async function setup(page, respond, url = "https://ameli.test/") {
  const html = fs.readFileSync(path.join(web, `Components/Pages/${page}.razor`), "utf8").replace(/^@.*$/gm, "").replace(/<AntiforgeryToken\s*\/>/g, '<input type="hidden" name="__RequestVerificationToken" value="supply-csrf" />');
  const dom = new JSDOM(html, { url, runScripts: "outside-only", pretendToBeVisual: true });
  const d = dom.window.document, calls = []; d.getElementById("supply-root").dataset.id = page === "SupplierEditor" ? "supplier-1" : "purchase-1";
  Object.defineProperty(dom.window.crypto, "randomUUID", { value: randomUUID }); dom.window.confirm = () => true;
  dom.window.fetch = async (url, init) => { const call = { url, ...init, body: init.body ? JSON.parse(init.body) : null }; calls.push(call); return respond(call, calls.length); };
  dom.window.eval(fs.readFileSync(path.join(web, "wwwroot/js/supply.js"), "utf8"));
  await new Promise(r => d.addEventListener("DOMContentLoaded", r, { once: true }));
  return { dom, d, calls, form: id => d.getElementById(id), input: (id, name) => d.getElementById(id).elements.namedItem(name), submit: id => d.getElementById(id).dispatchEvent(new dom.window.Event("submit", { bubbles: true, cancelable: true })) };
}
function clickByText(h, selector, text) { [...h.d.querySelectorAll(selector)].find(e => e.textContent === text).click(); }
function fillAdjustment(h, { quantity = 2, reason = "Conteo físico", observation = "Diferencia verificada" } = {}) {
  h.input("inventory-adjustment", "Type").value = "Salida"; h.input("inventory-adjustment", "Quantity").value = String(quantity); h.input("inventory-adjustment", "Reason").value = reason; h.input("inventory-adjustment", "Observation").value = observation; h.input("inventory-adjustment", "Confirmed").checked = true;
}
function choosePurchaseSupplier(h) { h.input("purchase-editor", "SupplierId").value = "supplier-1"; h.input("purchase-editor", "SupplierId").dispatchEvent(new h.dom.window.Event("change")); h.d.querySelector('[data-field="ProductId"]').value = "product-1"; h.d.querySelector('[data-field="ProductId"]').dispatchEvent(new h.dom.window.Event("change")); }

test("GOL019: invalid email and phone are marked together and typed contacts remain", async () => {
  const h = await setup("SupplierEditor", () => json({ supplier: supplier(), openOrders: [] }));
  try { await wait(() => h.input("supplier-edit-form", "Name").value); h.input("supplier-edit-form", "Email").value = "mal"; h.input("supplier-edit-form", "Phone").value = "1234"; h.input("supplier-edit-form", "Address").value = "Dirección por guardar"; const before = h.calls.length; h.submit("supplier-edit-form"); assert.equal(h.calls.length, before); assert.ok(h.d.querySelector('#supplier-edit-form [data-error="Email"]').textContent); assert.ok(h.d.querySelector('#supplier-edit-form [data-error="Phone"]').textContent); assert.equal(h.input("supplier-edit-form", "Address").value, "Dirección por guardar"); } finally { h.dom.window.close(); }
});
test("GOL019: saving sends all contact fields, revision and CSRF token", async () => {
  const h = await setup("SupplierEditor", call => json({ supplier: { ...supplier(), ...(call.body || {}) }, openOrders: [] }));
  try { await wait(() => h.input("supplier-edit-form", "Name").value); h.input("supplier-edit-form", "Address").value = "Nueva dirección"; h.input("supplier-edit-form", "ContactName").value = "Nuevo contacto"; h.submit("supplier-edit-form"); await wait(() => h.d.getElementById("supplier-feedback").textContent.includes("Proveedor actualizado")); const call = h.calls.at(-1); assert.equal(call.method, "PUT"); assert.equal(call.body.address, "Nueva dirección"); assert.equal(call.body.contactName, "Nuevo contacto"); assert.equal(call.body.revision, "supplier-revision"); assert.equal(call.headers["X-CSRF-TOKEN"], "supply-csrf"); } finally { h.dom.window.close(); }
});
test("GOL019: forbidden initial access leaves editing disabled and performs no update", async () => {
  const h = await setup("SupplierEditor", () => json({ message: "No tienes permiso" }, 403));
  try { await wait(() => h.d.getElementById("supplier-feedback").textContent.includes("permiso")); assert.equal(h.d.querySelector('#supplier-edit-form [type="submit"]').disabled, true); h.submit("supplier-edit-form"); assert.equal(h.calls.length, 1); } finally { h.dom.window.close(); }
});
test("GOL020: blocking orders are linked and deactivation errors preserve the reason", async () => {
  const open = [{ id: "purchase-1", number: "OC-PENDIENTE", status: "Parcialmente recibida" }];
  const h = await setup("SupplierEditor", call => call.method === "PUT" ? json({ message: "Completa o cancela las órdenes", errors: { IsActive: ["OC-PENDIENTE: Parcialmente recibida"] } }, 409) : json({ supplier: supplier(), openOrders: open }));
  try { await wait(() => h.d.getElementById("supplier-open-orders").querySelector("a")); h.input("supplier-availability-form", "Reason").value = "Suspender temporalmente"; h.input("supplier-availability-form", "Confirmed").checked = true; h.submit("supplier-availability-form"); await wait(() => h.d.querySelector('#supplier-availability-form [data-error="IsActive"]').textContent.includes("OC-PENDIENTE")); assert.equal(h.input("supplier-availability-form", "Reason").value, "Suspender temporalmente"); assert.match(h.d.getElementById("supplier-state").textContent, /Activo/); assert.equal(h.d.querySelector("#supplier-open-orders a").getAttribute("href"), "/administracion/compras/purchase-1"); } finally { h.dom.window.close(); }
});
test("GOL020: reactivation needs confirmation and preserves unsaved contact edits", async () => {
  const h = await setup("SupplierEditor", call => json({ supplier: { ...supplier(), isActive: call.method === "PUT" }, openOrders: [] }));
  try { await wait(() => h.input("supplier-edit-form", "Name").value); h.input("supplier-edit-form", "Name").value = "Nombre sin guardar"; h.submit("supplier-availability-form"); assert.equal(h.calls.length, 1); h.input("supplier-availability-form", "Confirmed").checked = true; h.submit("supplier-availability-form"); await wait(() => h.d.getElementById("supplier-state").textContent.endsWith("Activo")); assert.equal(h.calls.at(-1).body.confirmed, true); assert.equal(h.calls.at(-1).body.isActive, true); assert.equal(h.input("supplier-edit-form", "Name").value, "Nombre sin guardar"); } finally { h.dom.window.close(); }
});
test("GOL021: empty filtered inventory has exact message and clear restores rows", async () => {
  const h = await setup("Inventory", call => json(inventory(new URL(call.url, "https://ameli.test").searchParams.has("Sku") ? [] : [product(), { ...product(), id: "p2", sku: "AML-002", isActive: false }])));
  try { await wait(() => h.d.querySelectorAll("#inventory-results tbody tr").length === 2); assert.match(h.d.getElementById("inventory-results").textContent, /Inactivo/); h.input("inventory-filters", "Sku").value = "SIN-SKU"; h.input("inventory-filters", "SupplierId").value = "supplier-1"; h.input("inventory-filters", "StockLevel").value = "out"; h.submit("inventory-filters"); await wait(() => h.d.getElementById("inventory-results").textContent.includes("No se encontraron existencias para los filtros seleccionados")); assert.match(h.calls.at(-1).url, /StockLevel=out/); assert.match(h.calls.at(-1).url, /SupplierId=supplier-1/); assert.equal(h.input("inventory-filters", "Sku").value, "SIN-SKU"); h.d.getElementById("inventory-clear").click(); await wait(() => h.d.querySelectorAll("#inventory-results tbody tr").length === 2); assert.equal(h.input("inventory-filters", "StockLevel").value, ""); } finally { h.dom.window.close(); }
});
test("GOL022: excessive exit displays maximum, retains inputs and does not refresh balances", async () => {
  const h = await setup("Inventory", call => call.method === "POST" ? json({ message: "Máximo disponible: 12", errors: { Quantity: ["Máximo disponible: 12"] } }, 409) : json(inventory()));
  try { await wait(() => h.d.querySelector("#inventory-results button")); clickByText(h, "#inventory-results button", "Ajustar"); fillAdjustment(h, { quantity: 13 }); h.submit("inventory-adjustment"); await wait(() => h.d.querySelector('#inventory-adjustment [data-error="Quantity"]').textContent.includes("12")); assert.equal(h.input("inventory-adjustment", "Quantity").value, "13"); assert.equal(h.input("inventory-adjustment", "Reason").value, "Conteo físico"); assert.equal(h.calls.length, 2); assert.equal(h.d.getElementById("adjustment-fields").disabled, false); } finally { h.dom.window.close(); }
});
test("GOL022: missing justification marks both fields before sending", async () => {
  const h = await setup("Inventory", () => json(inventory()));
  try { await wait(() => h.d.querySelector("#inventory-results button")); clickByText(h, "#inventory-results button", "Ajustar"); fillAdjustment(h, { reason: "   ", observation: "" }); const count = h.calls.length; h.submit("inventory-adjustment"); assert.equal(h.calls.length, count); assert.ok(h.d.querySelector('#inventory-adjustment [data-error="Reason"]').textContent); assert.ok(h.d.querySelector('#inventory-adjustment [data-error="Observation"]').textContent); } finally { h.dom.window.close(); }
});
test("GOL022: lost adjustment response reuses the request id and locks selection until retry", async () => {
  let attempts = 0;
  const h = await setup("Inventory", call => { if (call.method !== "POST") return json(inventory([{ ...product(), availableStock: attempts ? 10 : 12, revision: attempts ? "revision-new" : "product-revision" }])); if (++attempts === 1) throw new TypeError("Network interrupted after commit"); return json({ balanceBefore: 12, balanceAfter: 10, occurredAtUtc: "2026-12-01T18:00:00Z", responsibleName: "Administradora" }); });
  try { await wait(() => h.d.querySelector("#inventory-results button")); clickByText(h, "#inventory-results button", "Ajustar"); fillAdjustment(h); h.submit("inventory-adjustment"); await wait(() => h.d.querySelector('#inventory-adjustment [type="submit"]').textContent === "Reintentar ajuste"); assert.equal(h.d.getElementById("adjustment-fields").disabled, true); const first = h.calls.find(c => c.method === "POST"); h.submit("inventory-adjustment"); await wait(() => h.d.getElementById("adjustment-feedback").textContent.includes("Ajuste registrado")); const writes = h.calls.filter(c => c.method === "POST"); assert.equal(writes.length, 2); assert.deepEqual(writes[1].body, first.body); assert.equal(h.d.getElementById("adjustment-fields").disabled, false); } finally { h.dom.window.close(); }
});
test("GOL023: forecast exposes low confidence, 85% objective, minimum reference and draft link", async () => {
  const h = await setup("Inventory", call => call.method === "POST" ? json({ ...forecast(), horizonDays: call.body.horizonDays }) : json(inventory()));
  try { await wait(() => h.d.querySelector("#inventory-results button")); clickByText(h, "#inventory-results button", "Predecir demanda"); h.input("inventory-forecast", "HorizonDays").value = "90"; h.submit("inventory-forecast"); await wait(() => h.d.querySelector("#forecast-results a")); assert.equal(h.calls.at(-1).body.horizonDays, 90); const text = h.d.getElementById("forecast-results").textContent; assert.match(text, /Baja/); assert.match(text, /Sin validar/); assert.match(text, /85%/); assert.match(text, /Referencia: mínimo 5/); assert.equal(h.d.querySelector("#forecast-results a").getAttribute("href"), "/administracion/compras/nueva?prediccion=forecast-1"); assert.match(text, /Borrador/); } finally { h.dom.window.close(); }
});
test("GOL024: incomplete draft marks supplier, expected date, quantity and cost together", async () => {
  const h = await setup("PurchaseOrderEditor", () => json(purchaseOptions()));
  try { await wait(() => !h.d.getElementById("purchase-save").disabled); h.submit("purchase-editor"); assert.equal(h.calls.length, 1); for (const key of ["SupplierId", "ExpectedDate", "Lines[0].Quantity", "Lines[0].UnitCost"]) assert.ok([...h.d.querySelectorAll("[data-error]")].find(e => e.dataset.error === key).textContent, key); assert.equal(h.input("purchase-editor", "ExpectedDate").value, ""); } finally { h.dom.window.close(); }
});
test("GOL024: draft from low confidence forecast requires acknowledgement and stays Draft", async () => {
  const h = await setup("PurchaseOrderEditor", call => call.method === "POST" ? json({ ...purchase(), sourceForecastId: "forecast-1", humanReviewed: true }) : json(purchaseOptions(forecast())), "https://ameli.test/administracion/compras/nueva?prediccion=forecast-1");
  try { await wait(() => !h.d.getElementById("purchase-save").disabled); h.input("purchase-editor", "ExpectedDate").value = "2026-12-05"; assert.equal(h.d.querySelector('[data-field="Quantity"]').value, "5"); h.submit("purchase-editor"); assert.equal(h.calls.length, 1); assert.ok(h.d.querySelector('[data-error="ReviewAcknowledged"]').textContent); h.input("purchase-editor", "ReviewAcknowledged").checked = true; h.submit("purchase-editor"); await wait(() => !h.d.getElementById("purchase-created").classList.contains("oculto")); const call = h.calls.at(-1); assert.equal(call.body.sourceForecastId, "forecast-1"); assert.equal(call.body.reviewAcknowledged, true); assert.equal(call.body.supplierId, "supplier-1"); assert.match(h.d.getElementById("purchase-created").textContent, /Borrador/); assert.equal(h.calls.filter(c => c.method === "POST").length, 1); } finally { h.dom.window.close(); }
});
test("GOL024: unavailable product rejection retains complete draft for correction", async () => {
  const h = await setup("PurchaseOrderEditor", call => call.method === "POST" ? json({ message: "Producto Inactivo", errors: { "Lines[0].ProductId": ["Selecciona un producto activo"] } }, 409) : json(purchaseOptions()));
  try { await wait(() => !h.d.getElementById("purchase-save").disabled); choosePurchaseSupplier(h); h.input("purchase-editor", "ExpectedDate").value = "2026-12-05"; h.d.querySelector('[data-field="Quantity"]').value = "3"; h.submit("purchase-editor"); await wait(() => h.d.querySelector('[data-error="Lines[0].ProductId"]').textContent.includes("activo")); assert.equal(h.input("purchase-editor", "SupplierId").value, "supplier-1"); assert.equal(h.d.querySelector('[data-field="Quantity"]').value, "3"); assert.equal(h.d.getElementById("purchase-fields").disabled, false); } finally { h.dom.window.close(); }
});
test("GOL024: interrupted draft submission retries same body and prevents double submission", async () => {
  let attempts = 0;
  const h = await setup("PurchaseOrderEditor", call => { if (call.method !== "POST") return json(purchaseOptions()); if (++attempts === 1) throw new TypeError("Response lost"); return json(purchase()); });
  try { await wait(() => !h.d.getElementById("purchase-save").disabled); choosePurchaseSupplier(h); h.input("purchase-editor", "ExpectedDate").value = "2026-12-05"; h.d.querySelector('[data-field="Quantity"]').value = "3"; h.submit("purchase-editor"); h.submit("purchase-editor"); await wait(() => h.d.getElementById("purchase-save").textContent.includes("Reintentar")); const first = h.calls.find(c => c.method === "POST"); assert.equal(attempts, 1); assert.equal(h.d.getElementById("purchase-fields").disabled, true); h.submit("purchase-editor"); await wait(() => !h.d.getElementById("purchase-created").classList.contains("oculto")); assert.deepEqual(h.calls.filter(c => c.method === "POST")[1].body, first.body); assert.equal(h.d.querySelectorAll("#purchase-created table").length, 1); } finally { h.dom.window.close(); }
});
test("GOL024: historical detail shows saved contacts and cancellation requires reason and confirmation", async () => {
  const h = await setup("PurchaseOrderDetails", call => json(call.method === "POST" ? { ...purchase(), status: "Cancelada", cancellationReason: call.body.reason } : purchase()));
  try { await wait(() => h.d.getElementById("purchase-details").textContent.includes("OC-UNICA")); assert.match(h.d.getElementById("purchase-details").textContent, /Dirección original/); h.submit("purchase-cancel"); assert.equal(h.calls.length, 1); h.input("purchase-cancel", "Reason").value = "Compra pospuesta"; h.input("purchase-cancel", "Confirmed").checked = true; h.submit("purchase-cancel"); await wait(() => h.d.getElementById("purchase-cancel-panel").classList.contains("oculto")); assert.equal(h.calls.at(-1).body.revision, "purchase-revision"); assert.match(h.d.getElementById("purchase-details").textContent, /Cancelada/); assert.match(h.d.getElementById("purchase-details").textContent, /Compra pospuesta/); } finally { h.dom.window.close(); }
});
test("GOL025: draft approval sends confirmation and renders approved state", async () => {
  const h = await setup("PurchaseOrderDetails", call => json(call.method === "POST" ? { ...purchase(), status: "Aprobada", approvedAtUtc: "2026-12-01T19:00:00Z", sentAtUtc: "2026-12-01T19:00:00Z", approvedByName: "Administradora" } : purchase()));
  try { await wait(() => h.d.getElementById("purchase-details").textContent.includes("OC-UNICA")); h.submit("purchase-approve"); assert.equal(h.calls.length, 1); h.input("purchase-approve", "Confirmed").checked = true; h.submit("purchase-approve"); await wait(() => h.d.getElementById("purchase-details").textContent.includes("Aprobada")); const call = h.calls.at(-1); assert.equal(call.url.endsWith("/approve-send"), true); assert.equal(call.body.revision, "purchase-revision"); assert.equal(call.body.confirmed, true); assert.match(h.d.getElementById("purchase-details").textContent, /Aprobada y enviada por/); assert.equal(h.d.getElementById("purchase-approve-panel").classList.contains("oculto"), true); } finally { h.dom.window.close(); }
});
test("GOL026: receive form sends supplier document and quantities, then updates state", async () => {
  const approved = { ...purchase(), status: "Aprobada" };
  const received = { ...approved, status: "Recibida", lines: [{ ...approved.lines[0], receivedQuantity: 3 }] };
  const h = await setup("PurchaseOrderDetails", call => json(call.method === "POST" ? { order: received, isDuplicateDocument: false, supplierDocument: "FAC-001", message: "Recepción registrada." } : approved));
  try {
    await wait(() => h.d.getElementById("purchase-details").textContent.includes("OC-UNICA"));
    h.input("purchase-receive", "SupplierDocument").value = "FAC-001";
    h.input("purchase-receive", "ReceptionDate").value = "2026-12-01";
    h.input("purchase-receive", "Confirmed").checked = true;
    h.submit("purchase-receive");
    await wait(() => h.d.getElementById("purchase-details").textContent.includes("Recibida"));
    const call = h.calls.at(-1);
    assert.equal(call.url.endsWith("/receive"), true);
    assert.equal(call.body.supplierDocument, "FAC-001");
    assert.equal(call.body.lines[0].quantityReceived, 3);
    assert.equal(h.d.getElementById("purchase-receive-panel").classList.contains("oculto"), true);
  } finally { h.dom.window.close(); }
});
