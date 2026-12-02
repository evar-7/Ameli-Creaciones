"use strict";
document.addEventListener("DOMContentLoaded", () => {
  const root = document.getElementById("analytics");
  if (!root) return;
  const form = document.getElementById("analytics-filters");
  const feedback = document.getElementById("analytics-feedback");
  const updated = document.getElementById("analytics-updated");
  const refresh = document.getElementById("analytics-refresh");
  const exportButtons = [...root.querySelectorAll("[data-export-format]")];
  const csrf = form.querySelector('[name="__RequestVerificationToken"]')?.value || "";
  const input = name => form.elements.namedItem(name);
  const element = (tag, text, cls) => { const e = document.createElement(tag); if (text != null) e.textContent = text; if (cls) e.className = cls; return e; };
  const number = value => new Intl.NumberFormat("es-CR", { maximumFractionDigits: 2 }).format(value ?? 0);
  const money = value => new Intl.NumberFormat("es-CR", { style: "currency", currency: "CRC", maximumFractionDigits: 2 }).format(value ?? 0);
  const timestamp = value => new Intl.DateTimeFormat("es-CR", { timeZone: "America/Costa_Rica", dateStyle: "short", timeStyle: "medium", hour12: false }).format(new Date(value)) + " (Costa Rica)";
  const percent = value => value == null ? "Sin base comparable" : number(value) + "%";
  const show = (message, ok = false) => { feedback.textContent = message; feedback.className = "feedback " + (ok ? "success" : "error"); };
  let snapshot = null, activeQuery = "", busy = false, exporting = false, sequence = 0, controller = null;
  const buttons = () => { refresh.disabled = busy; exportButtons.forEach(b => b.disabled = !snapshot || busy || exporting); };
  async function request(path, method = "GET", body, signal) {
    const headers = { Accept: "application/json" };
    if (body !== undefined) { headers["Content-Type"] = "application/json"; headers["X-CSRF-TOKEN"] = csrf; }
    const response = await fetch(path, { method, headers, credentials: "same-origin", cache: "no-store", signal, body: body === undefined ? undefined : JSON.stringify(body) });
    if (!response.ok) {
      let error; try { error = await response.json(); } catch { error = {}; }
      throw new Error(error.message || "No se pudo completar la consulta. Reintenta.");
    }
    return response;
  }
  function section(id, title) {
    const target = document.getElementById(id); target.replaceChildren(element("h2", title)); return target;
  }
  function table(target, caption, columns, rows) {
    if (!rows.length) { target.append(element("p", "Sin registros para los filtros seleccionados.", "analytics-empty")); return; }
    const scroll = element("div", null, "analytics-table-scroll"), t = element("table", null, "analytics-table");
    t.append(element("caption", caption));
    const head = element("thead"), header = element("tr");
    columns.forEach(c => { const th = element("th", c); th.scope = "col"; header.append(th); }); head.append(header);
    const body = element("tbody");
    rows.forEach(row => { const tr = element("tr"); row.forEach(value => { const td = element("td"); if (value instanceof Node) td.append(value); else td.textContent = value ?? "No disponible"; tr.append(td); }); body.append(tr); });
    t.append(head, body); scroll.append(t); target.append(scroll);
  }
  function kpis(target, values) {
    const grid = element("div", null, "analytics-kpis");
    values.forEach(([title, value, previous]) => {
      const card = element("div", null, "analytics-kpi"); card.append(element("span", title), element("strong", value));
      if (previous !== undefined) card.append(element("small", "Anterior: " + previous)); grid.append(card);
    }); target.append(grid);
  }
  function fillFilters(data) {
    const f = data.filters;
    ["DateFrom", "DateTo", "Channel", "OrderStatus", "Segment", "Species"].forEach(name => input(name).value = f[name[0].toLowerCase() + name.slice(1)] || "");
    input("CategoryId").value = f.categoryId || ""; input("CompareSpecies").checked = f.compareSpecies;
  }
  function render(data, syncFilters) {
    const f = data.filters;
    const selectedCategory = input("CategoryId").value;
    input("CategoryId").replaceChildren(element("option", "Todas las categorías")); input("CategoryId").firstChild.value = "";
    data.categories.forEach(c => { const option = element("option", c.name); option.value = c.id; input("CategoryId").append(option); });
    input("CategoryId").value = selectedCategory;
    const knownSpecies = new Set([...input("Species").options].map(x => x.value));
    data.trends.forEach(t => { if (!knownSpecies.has(t.species)) { const o = element("option", t.species); o.value = t.species; input("Species").append(o); knownSpecies.add(t.species); } });
    if (syncFilters) fillFilters(data);
    document.getElementById("analytics-active-filters").textContent = `Filtros activos: ${f.dateFrom} a ${f.dateTo} · Canal: ${f.channel || "Todos"} · Estado: ${f.orderStatus || "Todos los estados de venta"} · Segmento: ${f.segment === "new" ? "Nuevos" : f.segment === "returning" ? "Recurrentes" : "Todos"} · Categoría: ${f.categoryName} · Especie: ${f.species || "Todas"} · Comparación: ${f.previousFrom} a ${f.previousTo}${f.compareSpecies ? " · Comparación por especie activada" : ""}.`;
    updated.textContent = `Actualizado: ${timestamp(data.updatedAtUtc)}. Última transacción del periodo: ${data.lastTransactionAtUtc ? timestamp(data.lastTransactionAtUtc) : "Sin transacciones"}. Actualización automática cada 30 segundos.`;
    const sales = section("analytics-sales", "Ventas"), d = data.dashboard;
    kpis(sales, [["Ventas", money(d.current.sales), money(d.previous.sales)], ["Pedidos", number(d.current.orders), number(d.previous.orders)], ["Ticket promedio", money(d.current.averageTicket), money(d.previous.averageTicket)], ["Unidades", number(d.current.units), number(d.previous.units)]]);
    sales.append(element("p", d.message, d.current.orders ? "analytics-note" : "analytics-empty"));
    sales.append(element("p", "Variación de ventas: " + percent(d.salesChangePercent), "analytics-note"));
    if (d.current.orders) table(sales, "Ventas por día", ["Fecha", "Ventas", "Pedidos", "Unidades"], d.days.map(day => [day.date, money(day.sales), number(day.orders), number(day.units)]));
    const purchases = section("analytics-purchases", "Comportamiento de compra"), p = data.purchases;
    purchases.append(element("p", p.message, p.customers ? "analytics-note" : "analytics-empty"));
    kpis(purchases, [["Clientes nuevos", number(p.newCustomers)], ["Clientes recurrentes", number(p.returningCustomers)], ["Frecuencia (pedidos/cliente)", number(p.frequency)], ["Gasto total", money(p.spending)], ["Gasto medio por cliente", money(p.averageCustomerSpending)], ["Recurrencia", percent(p.recurrencePercent)]]);
    if (p.customers) {
      table(purchases, "Segmentos agregados", ["Segmento", "Clientes", "Pedidos", "Gasto", "Frecuencia", "Gasto por cliente"], p.cohorts.map(c => [c.segment, number(c.customers), number(c.orders), money(c.spending), number(c.frequency), money(c.averageCustomerSpending)]));
      table(purchases, "Productos preferidos", ["Producto", "Unidades", "Pedidos", "Gasto atribuido"], p.products.map(x => [x.name, number(x.units), number(x.orders), money(x.spending)]));
    }
    const trends = section("analytics-trends", f.compareSpecies ? "Comparación de tendencias por especie" : "Tendencias por especie");
    if (data.hasLegacyProductDimensions) trends.append(element("p", "Este periodo incluye pedidos históricos cuyos atributos se recuperaron del catálogo al actualizar. Esas dimensiones pueden diferir de las originales.", "analytics-warning"));
    trends.append(element("p", `Cada porcentaje usa la base de su especie y dimensión. Mínimo de muestra: ${data.minimumTrendSamples} pedidos o solicitudes independientes. Un producto multicolor aporta a cada color.`, "analytics-note"));
    if (!data.recommendationMetricsAvailable) trends.append(element("p", "Las recomendaciones no tienen estado de pedido. Sus métricas no están disponibles con este filtro.", "analytics-warning"));
    function share(count, base, pct) {
      const value = element("span", `${number(count)} / ${number(base)} (${percent(pct)})`);
      if (base > 0) { const progress = element("progress"); progress.max = base; progress.value = count; progress.setAttribute("aria-label", `${number(count)} de ${number(base)}`); value.append(progress); }
      return value;
    }
    table(trends, "Volumen, variación y bases por especie", ["Especie", "Dimensión", "Valor", "Unidades / base", "Recomendaciones / base", "Volumen anterior", "Variación ventas", "Muestra"], data.trends.map(t => {
      const sample = element("span", `${number(t.salesSamples)} pedidos · ${data.recommendationMetricsAvailable ? number(t.recommendationSamples) : "N/A"} solicitudes`);
      if (t.insufficientSample) sample.append(element("strong", "Muestra insuficiente; evita conclusiones.", "analytics-warning"));
      return [t.species, t.dimension, t.value, share(t.units, t.salesBase, t.salesSharePercent), data.recommendationMetricsAvailable ? share(t.recommendations, t.recommendationBase, t.recommendationSharePercent) : "No aplica", `${number(t.previousUnits)} unidades · ${data.recommendationMetricsAvailable ? number(t.previousRecommendations) : "N/A"} recomendaciones`, percent(t.variationPercent), sample];
    }));
    const inventory = section("analytics-inventory", "Riesgos de inventario");
    inventory.append(element("p", "Stock actual y demanda estimada según los filtros activos. La compra sugerida cubre el horizonte y el mínimo. Los productos óptimos o en exceso no generan reposición.", "analytics-note"));
    table(inventory, "Clasificación y revisión de reposición", ["Producto", "Riesgo", "Stock / mínimo", "Demanda / horizonte", "Confianza y exactitud", "Fecha / cantidad sugerida", "Acción"], data.inventory.map(r => {
      const confidence = element("div", r.confidence);
      confidence.append(element("p", r.validatedAccuracyPercent == null ? "Exactitud sin validar" : `Exactitud validada: ${percent(r.validatedAccuracyPercent)} · Objetivo: ${percent(data.accuracyTargetPercent)}`));
      confidence.append(element("p", r.warning, r.requiresHumanReview ? "analytics-warning" : "analytics-note"));
      const action = element("div");
      if (r.suggestedQuantity > 0 && r.risk === "Quiebre") {
        const review = element("input"); review.type = "checkbox";
        const label = element("label", null, "analytics-review"); label.append(review, element("span", "Revisé la demanda, la advertencia y la cantidad sugerida.")); action.append(label);
        const button = element("button", "Crear borrador de orden", "boton secundario"); button.type = "button"; button.disabled = r.requiresHumanReview;
        review.addEventListener("change", () => button.disabled = r.requiresHumanReview && !review.checked);
        button.addEventListener("click", async () => {
          button.disabled = true;
          try {
            const result = await (await request("/account/analytics/purchase-drafts", "POST", { snapshotId: data.snapshotId, productId: r.productId, reviewAcknowledged: review.checked })).json();
            action.replaceChildren(element("p", `${result.status}: ${result.quantity} unidades. Referencia: ${result.id}`, "analytics-good"), inventoryLink);
          } catch (error) { show(error.message); button.disabled = r.requiresHumanReview && !review.checked; }
        }); action.append(button);
      } else action.textContent = r.risk === "Óptimo" ? "Sin orden necesaria" : r.risk === "Exceso" ? "Revisar rotación; sin reposición" : "Amplía el periodo y revisa los datos";
      const inventoryLink = element("a", "Ver existencias y demanda", "boton claro");
      inventoryLink.href = "/administracion/inventario?sku=" + encodeURIComponent(r.sku); action.append(inventoryLink);
      return [`${r.sku} · ${r.name}`, element("strong", r.risk, r.risk === "Óptimo" ? "analytics-good" : ""), `${number(r.stock)} / ${number(r.minimumStock)}`, r.estimatedDemand == null ? `Sin base · ${r.observedDays} días completos` : `${number(r.estimatedDemand)} unidades / ${r.horizonDays} días`, confidence, `${r.suggestedDate} · ${number(r.suggestedQuantity)} unidades`, action];
    }));
    document.getElementById("analytics-methodology").textContent = data.methodology;
  }
  async function load(query = activeQuery, syncFilters = false) {
    const current = ++sequence; controller?.abort(); controller = new AbortController(); busy = true; buttons();
    try {
      const data = await (await request("/account/analytics/report" + (query ? "?" + query : ""), "GET", undefined, controller.signal)).json();
      if (current !== sequence) return;
      render(data, syncFilters || !snapshot); snapshot = data; activeQuery = query;
      feedback.className = "feedback oculto";
    } catch (error) {
      if (current !== sequence || error.name === "AbortError") return;
      show(error.message);
      updated.textContent = snapshot ? `No se pudo actualizar. Últimos datos disponibles: ${timestamp(snapshot.updatedAtUtc)}.` : "No se recibieron datos. Reintenta para consultar el reporte.";
      if (!snapshot) ["analytics-sales", "analytics-purchases", "analytics-trends", "analytics-inventory"].forEach(id => document.getElementById(id).replaceChildren(element("p", "Datos no disponibles. Los filtros se conservan.", "analytics-empty")));
    } finally { if (current === sequence) { busy = false; buttons(); } }
  }
  form.addEventListener("submit", event => {
    event.preventDefault();
    if (input("DateFrom").value && input("DateTo").value && input("DateTo").value < input("DateFrom").value) { show("La fecha final debe ser igual o posterior a la inicial."); return; }
    const params = new URLSearchParams();
    ["DateFrom", "DateTo", "Channel", "OrderStatus", "Segment", "CategoryId", "Species"].forEach(name => { if (input(name).value) params.set(name, input(name).value); });
    params.set("CompareSpecies", String(input("CompareSpecies").checked)); void load(params.toString(), true);
  });
  input("CompareSpecies").addEventListener("change", () => { if (input("CompareSpecies").checked) input("Species").value = ""; });
  input("Species").addEventListener("change", () => { if (input("Species").value) input("CompareSpecies").checked = false; });
  document.getElementById("analytics-clear").addEventListener("click", () => { form.reset(); void load("", true); });
  refresh.addEventListener("click", () => void load());
  exportButtons.forEach(button => button.addEventListener("click", async () => {
    if (!snapshot || busy || exporting) return;
    exporting = true; buttons();
    const currentSnapshot = snapshot, format = button.dataset.exportFormat;
    try {
      const response = await request("/account/analytics/export", "POST", { snapshotId: currentSnapshot.snapshotId, report: document.getElementById("analytics-export-report").value, format });
      const blob = await response.blob();
      if (!blob.size) throw new Error("No se generó un archivo completo. Puedes reintentar.");
      const url = URL.createObjectURL(blob), link = element("a"); link.href = url;
      link.download = `Ameli-${document.getElementById("analytics-export-report").value}-${currentSnapshot.filters.dateFrom}-${currentSnapshot.filters.dateTo}.${format}`;
      document.body.append(link); link.click(); link.remove(); window.setTimeout(() => URL.revokeObjectURL(url), 1000);
      show("Reporte exportado con los filtros y datos mostrados.", true);
    } catch (error) { show(error.message); }
    finally { exporting = false; buttons(); }
  }));
  const timer = window.setInterval(() => { if (!document.hidden && !busy && !exporting) void load(); }, Number(root.dataset.refreshMs) || 30000);
  window.addEventListener("pagehide", () => { window.clearInterval(timer); controller?.abort(); });
  void load("", true);
});
