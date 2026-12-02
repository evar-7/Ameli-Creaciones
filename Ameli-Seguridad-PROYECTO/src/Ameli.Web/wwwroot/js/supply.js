"use strict";
document.addEventListener("DOMContentLoaded", () => {
  const root = document.getElementById("supply-root"); if (!root) return;
  const el = (tag, text, cls) => { const e = document.createElement(tag); if (text != null) e.textContent = text; if (cls) e.className = cls; return e; };
  const csrf = root.querySelector('[name="__RequestVerificationToken"]')?.value || "";
  const input = (form, name) => form.elements.namedItem(name);
  const number = value => new Intl.NumberFormat("es-CR", { maximumFractionDigits: 2 }).format(value ?? 0);
  const money = value => new Intl.NumberFormat("es-CR", { style: "currency", currency: "CRC", maximumFractionDigits: 2 }).format(value ?? 0);
  const date = value => value ? new Intl.DateTimeFormat("es-CR", { timeZone: "America/Costa_Rica", dateStyle: "short", timeStyle: "medium", hour12: false }).format(new Date(value)) : "Sin fecha histórica registrada";
  function message(target, text, ok = false) { target.textContent = text; target.className = "feedback " + (ok ? "success" : "error"); }
  function clear(form, target) { form.querySelectorAll("[data-error]").forEach(e => e.textContent = ""); form.querySelectorAll("[aria-invalid]").forEach(e => e.removeAttribute("aria-invalid")); target.className = "feedback oculto"; }
  function errors(form, target, error) {
    message(target, error.message || "No se pudo completar la operación.");
    for (const [name, details] of Object.entries(error.errors || {})) {
      const field = [...form.querySelectorAll("[data-error]")].find(e => name.toLowerCase() === e.dataset.error.toLowerCase() || name.toLowerCase().endsWith("." + e.dataset.error.toLowerCase()));
      if (field) { field.textContent = details.join(" "); input(form, field.dataset.error)?.setAttribute("aria-invalid", "true"); }
    }
  }
  function valid(form, target) {
    const issues = {};
    for (const field of [...form.elements]) {
      if (!field.name || field.disabled || field.type === "submit" || field.type === "button") continue;
      if (!field.checkValidity() || field.required && field.type !== "checkbox" && !field.value.trim()) issues[field.name] = [field.validationMessage || "Completa este dato."];
    }
    if (Object.keys(issues).length) { errors(form, target, { message: "Revisa los datos señalados.", errors: issues }); return false; } return true;
  }
  async function request(path, method = "GET", body, signal) {
    const response = await fetch("/account/supply/" + path, { method, credentials: "same-origin", cache: "no-store", signal,
      headers: body === undefined ? { Accept: "application/json" } : { "Content-Type": "application/json", "X-CSRF-TOKEN": csrf, Accept: "application/json" }, body: body === undefined ? undefined : JSON.stringify(body) });
    if (!response.ok) { let data; try { data = await response.json(); } catch { data = {}; } const e = new Error(data.message || "No se pudo completar la operación."); e.status = response.status; e.errors = data.errors; e.code = data.code; throw e; }
    return response.json();
  }
  function table(target, title, columns, rows) {
    const scroll = el("div", null, "supply-table-scroll"), t = el("table", null, "supply-table"); t.append(el("caption", title));
    const head = el("thead"), hr = el("tr"); columns.forEach(c => { const h = el("th", c); h.scope = "col"; hr.append(h); }); head.append(hr); t.append(head);
    const body = el("tbody"); rows.forEach(values => { const row = el("tr"); values.forEach(v => { const c = el("td"); if (v instanceof Node) c.append(v); else c.textContent = v ?? "—"; row.append(c); }); body.append(row); }); t.append(body); scroll.append(t); target.append(scroll);
  }
  function button(label, action) { const b = el("button", label, "boton secundario"); b.type = "button"; b.addEventListener("click", action); return b; }
  function pager(target, data, load) { const nav = el("nav", null, "supply-pager"); nav.setAttribute("aria-label", "Páginas de resultados"); if (data.page > 1) nav.append(button("Anterior", () => void load(data.page - 1))); nav.append(el("span", `Página ${data.page} de ${Math.max(1, data.totalPages)} · ${data.total} registros`)); if (data.page < data.totalPages) nav.append(button("Siguiente", () => void load(data.page + 1))); target.append(nav); }
  function options(select, items, placeholder, value = select.value) { select.replaceChildren(el("option", placeholder)); select.firstChild.value = ""; items.forEach(i => { const o = el("option", i.name + (i.isActive === false ? " · Inactivo" : "")); o.value = i.id; select.append(o); }); select.value = value || ""; }
  function forecastSummary(target, data) {
    target.replaceChildren(el("h3", `${data.sku} · ${data.productName}`));
    const box = el("div", null, "supply-summary");
    for (const [label, value] of [["Horizonte", `${data.horizonDays} días`], ["Demanda estimada", data.estimatedDemand == null ? "Sin predicción validada" : number(data.estimatedDemand)], ["Stock proyectado", data.projectedStock == null ? "Referencia: mínimo " + number(data.minimumStock) : number(data.projectedStock)], ["Confianza", data.confidence], ["Exactitud validada", data.accuracyPercent == null ? "Sin validar" : number(data.accuracyPercent) + "%"], ["Objetivo de exactitud", number(data.accuracyTargetPercent) + "%"], ["Fecha sugerida", data.suggestedDate], ["Cantidad de reposición", number(data.suggestedQuantity)]]) { const cell = el("div"); cell.append(el("span", label), el("strong", value)); box.append(cell); }
    target.append(box, el("p", data.message, data.requiresHumanReview ? "supply-warning" : "supply-note"));
    if (data.hasStockoutAlert) target.append(el("p", "Alerta: posible desabastecimiento o stock inferior al mínimo. Revisa la reposición; la orden se guardará como Borrador.", "supply-warning"));
    target.append(el("p", `${data.method} · ${data.observedDays} días completos · Actualizado: ${date(data.generatedAtUtc)}`, "supply-note"));
  }
  function orderSummary(target, data) {
    target.replaceChildren(el("h2", data.number), el("p", `Estado: ${data.status} · Fecha esperada: ${data.expectedDate} · Total: ${money(data.total)}`));
    const s = data.supplier; target.append(el("h3", "Proveedor al crear la orden"), el("p", `${s.name} · ${s.email} · ${s.phone}`), el("p", `Dirección: ${s.address || "No registrada"} · Contacto: ${s.contactName || "No registrado"}`));
    table(target, "Productos y costos registrados", ["SKU", "Producto", "Cantidad", "Costo unitario", "Total", "Recibidas"], data.lines.map(l => [l.sku, l.name, number(l.quantity), money(l.unitCost), money(l.total), number(l.receivedQuantity)]));
    target.append(el("p", `Creada por ${data.createdByName} · ${date(data.createdAtUtc)} · Última actualización: ${date(data.updatedAtUtc)}`, "supply-note"));
    if (data.approvedAtUtc) target.append(el("p", `Aprobada y enviada por ${data.approvedByName || "usuario administrador"} · Aprobación: ${date(data.approvedAtUtc)} · Envío: ${date(data.sentAtUtc)}`, "supply-note"));
    if (data.cancellationReason) target.append(el("p", "Motivo de cancelación: " + data.cancellationReason));
  }

  async function supplierPage() {
    const form = document.getElementById("supplier-edit-form"), stateForm = document.getElementById("supplier-availability-form");
    const feedback = document.getElementById("supplier-feedback"), stateFeedback = document.getElementById("supplier-availability-feedback"), action = document.getElementById("supplier-availability-action"), save = form.querySelector('[type="submit"]');
    const path = "suppliers/" + root.dataset.id; let current;
    function state(data) {
      current = data.supplier; document.getElementById("supplier-state").textContent = "Estado actual: " + (current.isActive ? "Activo" : "Inactivo");
      document.getElementById("supplier-reason").classList.toggle("oculto", !current.isActive); input(stateForm, "Reason").required = current.isActive;
      action.textContent = current.isActive ? "Desactivar" : "Reactivar"; action.disabled = false;
      const open = document.getElementById("supplier-open-orders"); open.replaceChildren();
      if (data.openOrders.length) { open.append(el("p", "Órdenes que deben completarse o cancelarse antes de desactivar:", "supply-warning")); const list = el("ul"); data.openOrders.forEach(o => { const li = el("li"), link = el("a", `${o.number} · ${o.status}`); link.href = "/administracion/compras/" + encodeURIComponent(o.id); li.append(link); list.append(li); }); open.append(list); }
    }
    async function load() { save.disabled = true; const data = await request(path); state(data); ["Name", "Email", "Phone", "ContactName", "Address", "Notes"].forEach(n => input(form, n).value = current[n[0].toLowerCase() + n.slice(1)] || ""); save.disabled = false; }
    document.getElementById("supplier-reload").addEventListener("click", () => { if (confirm("¿Reemplazar lo escrito con la versión vigente?")) void load().catch(e => errors(form, feedback, e)); });
    form.addEventListener("submit", async event => {
      event.preventDefault(); if (save.disabled) return; clear(form, feedback); if (!current || !valid(form, feedback)) return; save.disabled = true;
      const body = { revision: current.revision }; ["Name", "Email", "Phone", "ContactName", "Address", "Notes"].forEach(n => body[n[0].toLowerCase() + n.slice(1)] = input(form, n).value.trim());
      try { state(await request(path, "PUT", body)); message(feedback, "Proveedor actualizado. Las órdenes históricas conservan sus contactos originales.", true); } catch (e) { errors(form, feedback, e); } finally { save.disabled = false; }
    });
    stateForm.addEventListener("submit", async event => {
      event.preventDefault(); if (action.disabled) return; clear(stateForm, stateFeedback); if (!current || !valid(stateForm, stateFeedback)) return; action.disabled = true;
      try { state(await request(path + "/availability", "PUT", { revision: current.revision, isActive: !current.isActive, reason: input(stateForm, "Reason").value.trim(), confirmed: input(stateForm, "Confirmed").checked })); stateForm.reset(); message(stateFeedback, "Disponibilidad actualizada. Los productos y compras históricas se conservan.", true); } catch (e) { errors(stateForm, stateFeedback, e); } finally { action.disabled = false; }
    });
    await load();
  }

  async function inventoryPage() {
    const filters = document.getElementById("inventory-filters"), results = document.getElementById("inventory-results"), feedback = document.getElementById("inventory-feedback");
    const adjust = document.getElementById("inventory-adjustment"), adjustResult = document.getElementById("adjustment-feedback"), fields = document.getElementById("adjustment-fields"), adjustButton = adjust.querySelector('[type="submit"]');
    const forecast = document.getElementById("inventory-forecast"), forecastResult = document.getElementById("forecast-results"), forecastFeedback = document.getElementById("forecast-feedback");
    let selected, forecastProduct, pendingAdjustment = null, loading = 0, pending = null, forecastVersion = 0;
    input(filters, "Sku").value = new URLSearchParams(location.search).get("sku") || "";
    function selectAdjustment(p) {
      if (pendingAdjustment) { message(adjustResult, "Hay un ajuste sin respuesta confirmada. Usa Reintentar ajuste antes de cambiar de producto."); return; }
      selected = p; adjust.reset(); clear(adjust, adjustResult); input(adjust, "Sku").value = p.sku;
      document.getElementById("inventory-adjustment-panel").classList.remove("oculto");
      message(adjustResult, `${p.name} · Disponible actual: ${number(p.availableStock)} · Reservado: ${number(p.reservedStock)}.`, true);
    }
    function selectForecast(p) { forecastVersion++; forecastProduct = p; document.getElementById("inventory-forecast-panel").classList.remove("oculto"); document.getElementById("forecast-product-name").value = `${p.sku} · ${p.name}`; forecastResult.replaceChildren(); forecastFeedback.className = "feedback oculto"; }
    async function movements(p, page = 1) {
      const target = document.getElementById("inventory-movements"); target.classList.remove("oculto"); target.replaceChildren(el("h2", "Movimientos: " + p.sku));
      try { const data = await request(`inventory/${encodeURIComponent(p.id)}/movements?page=${page}`); if (!data.items.length) target.append(el("p", "Sin movimientos registrados desde la habilitación del historial.")); else table(target, "Historial de movimientos", ["Fecha y hora", "Tipo", "Cantidad", "Saldo anterior", "Saldo nuevo", "Motivo / observación", "Responsable"], data.items.map(m => [date(m.occurredAtUtc), m.type, number(m.quantity), number(m.balanceBefore), number(m.balanceAfter), `${m.reason} · ${m.observation}`, `${m.responsibleName || "No registrado"} · ${m.responsibleRole || ""}`])); pager(target, data, n => movements(p, n)); } catch (e) { message(feedback, e.message); }
    }
    async function load(page = 1) {
      const version = ++loading; pending?.abort(); pending = new AbortController();
      const query = new URLSearchParams({ page }); ["Sku", "CategoryId", "SupplierId", "StockLevel", "IsActive"].forEach(n => { if (input(filters, n).value) query.set(n, input(filters, n).value); });
      try {
        const data = await request("inventory?" + query, "GET", undefined, pending.signal); if (version !== loading) return;
        options(input(filters, "CategoryId"), data.categories, "Todas"); options(input(filters, "SupplierId"), data.suppliers, "Todos"); results.replaceChildren(el("h2", "Existencias"), el("p", data.message, "supply-note"), el("p", "Actualizado: " + date(data.updatedAtUtc), "supply-note"));
        if (data.products.items.length) table(results, "Disponibilidad por producto", ["SKU / producto", "Disponible", "Reservado", "Mínimo", "Estado / nivel", "Último movimiento", "Acciones"], data.products.items.map(p => {
          const actions = el("div", null, "grupo-botones"); actions.append(button("Ajustar", () => selectAdjustment(p)), button("Predecir demanda", () => selectForecast(p)), button("Movimientos", () => void movements(p)));
          return [`${p.sku} · ${p.name}`, number(p.availableStock), number(p.reservedStock), number(p.minimumStock), `${p.isActive ? "Activo" : "Inactivo"} · ${p.stockLevel}`, date(p.lastMovementAtUtc), actions];
        }));
        pager(results, data.products, load);
        if (selected && !pendingAdjustment) { const updated = data.products.items.find(p => p.id === selected.id); if (updated) selected = updated; }
        feedback.className = "feedback oculto";
      } catch (e) { if (e.name !== "AbortError") message(feedback, e.message); }
    }
    filters.addEventListener("submit", e => { e.preventDefault(); void load(); }); document.getElementById("inventory-clear").addEventListener("click", () => { filters.reset(); void load(); });
    adjust.addEventListener("submit", async e => {
      e.preventDefault(); if (adjustButton.disabled) return; clear(adjust, adjustResult); if (!selected || !pendingAdjustment && !valid(adjust, adjustResult)) return;
      if (!pendingAdjustment) pendingAdjustment = { requestId: crypto.randomUUID(), sku: selected.sku, revision: selected.revision, type: input(adjust, "Type").value, quantity: Number(input(adjust, "Quantity").value), reason: input(adjust, "Reason").value.trim(), observation: input(adjust, "Observation").value.trim(), confirmed: input(adjust, "Confirmed").checked };
      fields.disabled = true; adjustButton.disabled = true;
      try { const data = await request("inventory/adjustments", "POST", pendingAdjustment); pendingAdjustment = null; fields.disabled = false; adjust.reset(); input(adjust, "Sku").value = selected.sku; message(adjustResult, `Ajuste registrado: saldo ${number(data.balanceBefore)} → ${number(data.balanceAfter)} · ${date(data.occurredAtUtc)} · ${data.responsibleName}.`, true); adjustButton.textContent = "Confirmar ajuste"; await load(); }
      catch (error) { errors(adjust, adjustResult, error); if (error.status && error.status < 500) { pendingAdjustment = null; fields.disabled = false; } else { message(adjustResult, "No se confirmó la respuesta. Reintenta el mismo ajuste; se conserva su referencia para evitar duplicarlo."); adjustButton.textContent = "Reintentar ajuste"; } }
      finally { adjustButton.disabled = false; }
    });
    forecast.addEventListener("submit", async e => {
      e.preventDefault(); if (!forecastProduct) return; const version = ++forecastVersion, product = forecastProduct, submit = forecast.querySelector('[type="submit"]'); submit.disabled = true;
      try { const data = await request("forecasts", "POST", { productId: product.id, horizonDays: Number(input(forecast, "HorizonDays").value) }); if (version !== forecastVersion) return; forecastSummary(forecastResult, data); if (data.purchaseUrl && data.suggestedQuantity > 0) { const link = el("a", "Iniciar orden de compra en Borrador", "boton primario"); link.href = data.purchaseUrl; forecastResult.append(link); } forecastFeedback.className = "feedback oculto"; }
      catch (error) { if (version === forecastVersion) message(forecastFeedback, error.message); } finally { submit.disabled = false; }
    });
    await load();
  }

  async function purchaseList() {
    const filters = document.getElementById("purchase-filters"), target = document.getElementById("purchases-results"), feedback = document.getElementById("purchases-feedback");
    async function load(page = 1) {
      const query = new URLSearchParams({ page }); ["Search", "Status"].forEach(n => { if (input(filters, n).value) query.set(n, input(filters, n).value); });
      try { const data = await request("purchases?" + query); target.replaceChildren(el("h2", "Compras registradas")); if (!data.items.length) target.append(el("p", "No se encontraron órdenes para los filtros seleccionados.")); else table(target, "Órdenes de compra", ["Número", "Proveedor histórico", "Estado", "Fecha esperada", "Total", "Acciones"], data.items.map(o => { const a = el("a", "Ver orden", "boton secundario"); a.href = "/administracion/compras/" + encodeURIComponent(o.id); return [o.number, o.supplier.name, o.status, o.expectedDate, money(o.total), a]; })); pager(target, data, load); } catch (e) { message(feedback, e.message); }
    }
    filters.addEventListener("submit", e => { e.preventDefault(); void load(); }); document.getElementById("purchases-clear").addEventListener("click", () => { filters.reset(); void load(); }); await load();
  }
  async function purchaseCreate() {
    const form = document.getElementById("purchase-editor"), fields = document.getElementById("purchase-fields"), feedback = document.getElementById("purchase-feedback"), save = document.getElementById("purchase-save"), lines = document.getElementById("purchase-lines");
    const forecastId = new URLSearchParams(location.search).get("prediccion"); let data, pendingOrder = null;
    function total() { let cents = 0; for (const row of lines.children) cents += Math.round(Number(row.querySelector('[data-field="UnitCost"]').value || 0) * 100) * Number(row.querySelector('[data-field="Quantity"]').value || 0); document.getElementById("purchase-total").textContent = "Total: " + money(cents / 100); }
    function renumber() { [...lines.children].forEach((row, i) => { row.querySelectorAll("[data-field]").forEach(f => f.name = `Lines[${i}].${f.dataset.field}`); row.querySelectorAll("[data-line-error]").forEach(f => f.dataset.error = `Lines[${i}].${f.dataset.lineError}`); }); total(); }
    function addLine(productId = "", quantity = "") {
      const row = el("div", null, "supply-line"), grid = el("div", null, "supply-grid");
      const controls = {};
      for (const [name, label, tag] of [["ProductId", "Producto activo", "select"], ["Quantity", "Cantidad entera", "input"], ["UnitCost", "Costo unitario CRC", "input"]]) {
        const labelNode = el("label", label), field = el(tag); field.dataset.field = name; field.required = true;
        if (tag === "input") { field.type = "number"; field.min = name === "Quantity" ? "1" : "0"; field.max = name === "Quantity" ? "100000" : "99999999.99"; field.step = name === "Quantity" ? "1" : ".01"; }
        const error = el("small", null, "field-error"); error.dataset.lineError = name; labelNode.append(field, error); grid.append(labelNode); controls[name] = field;
      }
      options(controls.ProductId, data.products.filter(p => p.supplierId === input(form, "SupplierId").value).map(p => ({ id: p.id, name: `${p.sku} · ${p.name}` })), "Seleccionar producto", productId);
      const setCost = () => { const p = data.products.find(p => p.id === controls.ProductId.value); controls.UnitCost.value = p && p.unitCost > 0 ? p.unitCost.toFixed(2) : ""; total(); };
      controls.ProductId.addEventListener("change", setCost); controls.Quantity.value = quantity; controls.Quantity.addEventListener("input", total); controls.UnitCost.addEventListener("input", total);
      grid.append(button("Quitar", () => { row.remove(); renumber(); })); row.append(grid); lines.append(row); setCost(); renumber();
    }
    function supplierContact() { const s = data.suppliers.find(s => s.id === input(form, "SupplierId").value); document.getElementById("purchase-supplier-contact").textContent = s ? `${s.name} · ${s.email} · ${s.phone} · ${s.address || "Dirección no registrada"} · Contacto: ${s.contactName || "No registrado"}` : "Selecciona el proveedor para agregar sus productos."; }
    input(form, "SupplierId").addEventListener("change", () => { supplierContact(); lines.replaceChildren(); addLine(); });
    document.getElementById("purchase-add-line").addEventListener("click", () => { if (lines.children.length < 100) addLine(); });
    form.addEventListener("submit", async e => {
      e.preventDefault(); if (save.disabled) return; clear(form, feedback); if (!data || !pendingOrder && !valid(form, feedback)) return;
      if (!pendingOrder && !lines.children.length) { errors(form, feedback, { message: "Agrega al menos un producto.", errors: { Lines: ["La orden requiere productos."] } }); return; }
      if (!pendingOrder) pendingOrder = { requestId: crypto.randomUUID(), supplierId: input(form, "SupplierId").value || null, expectedDate: input(form, "ExpectedDate").value || null, sourceForecastId: forecastId || null, reviewAcknowledged: input(form, "ReviewAcknowledged").checked, lines: [...lines.children].map(row => ({ productId: row.querySelector('[data-field="ProductId"]').value || null, quantity: Number(row.querySelector('[data-field="Quantity"]').value), unitCost: Number(row.querySelector('[data-field="UnitCost"]').value) })) };
      fields.disabled = true; save.disabled = true;
      try { const created = await request("purchases", "POST", pendingOrder); pendingOrder = null; const target = document.getElementById("purchase-created"); target.classList.remove("oculto"); orderSummary(target, created); const link = el("a", "Ver orden de compra", "boton primario"); link.href = "/administracion/compras/" + encodeURIComponent(created.id); target.append(link); form.classList.add("oculto"); message(feedback, "Orden creada en Borrador. Las existencias se conservan.", true); }
      catch (error) { errors(form, feedback, error); if (error.status && error.status < 500) { pendingOrder = null; fields.disabled = false; if (data.forecast) input(form, "SupplierId").disabled = true; } else { save.textContent = "Reintentar guardar el mismo borrador"; message(feedback, "No se confirmó la respuesta. Reintenta: se conserva la misma referencia para evitar órdenes duplicadas."); } }
      finally { save.disabled = false; }
    });
    data = await request("purchases/options" + (forecastId ? "?forecastId=" + encodeURIComponent(forecastId) : ""));
    options(input(form, "SupplierId"), data.suppliers, "Seleccionar proveedor"); input(form, "ExpectedDate").min = data.today; fields.disabled = false; save.disabled = false;
    if (data.forecast) {
      input(form, "SupplierId").value = data.forecast.supplierId; input(form, "SupplierId").disabled = true; supplierContact();
      forecastSummary(document.getElementById("purchase-forecast-source"), data.forecast); addLine(data.forecast.productId, data.forecast.suggestedQuantity);
      document.getElementById("purchase-review-label").classList.remove("oculto"); input(form, "ReviewAcknowledged").required = data.forecast.requiresHumanReview;
    } else { supplierContact(); addLine(); }
  }
  async function purchaseDetail() {
    const target = document.getElementById("purchase-details"), form = document.getElementById("purchase-cancel"), approve = document.getElementById("purchase-approve"), receive = document.getElementById("purchase-receive"), feedback = document.getElementById("purchase-detail-feedback"); let current;
    const path = "purchases/" + root.dataset.id;
    const lineErrors = document.getElementById("purchase-approve-line-errors");
    const receiveLines = document.getElementById("purchase-receive-lines");
    function renderApproveErrors(error) {
      lineErrors.replaceChildren();
      const entries = Object.entries(error.errors || {}).filter(([key]) => key.startsWith("Lines["));
      if (!entries.length) { lineErrors.classList.add("oculto"); return; }
      for (const [field, details] of entries) lineErrors.append(el("li", `${field}: ${details.join(" ")}`));
      lineErrors.classList.remove("oculto");
    }
    function renderReceiveLines(data) {
      receiveLines.replaceChildren();
      const wrapper = el("div", null, "supply-grid");
      data.lines.forEach((line, index) => {
        const pending = Math.max(0, line.quantity - line.receivedQuantity);
        const label = el("label", `${line.sku} · ${line.name} (pendiente: ${number(pending)})`);
        const qty = el("input");
        qty.type = "number"; qty.min = "0"; qty.max = String(pending); qty.step = "1";
        qty.name = `Lines[${index}].QuantityReceived`; qty.dataset.productId = line.productId;
        qty.value = pending > 0 ? String(pending) : "0";
        const err = el("small", null, "field-error"); err.dataset.error = `Lines[${index}].QuantityReceived`;
        label.append(qty, err); wrapper.append(label);
      });
      receiveLines.append(wrapper);
    }
    function render(data) {
      current = data; orderSummary(target, data); lineErrors.classList.add("oculto"); lineErrors.replaceChildren();
      renderReceiveLines(data);
      document.getElementById("purchase-approve-panel").classList.toggle("oculto", data.status !== "Borrador");
      document.getElementById("purchase-receive-panel").classList.toggle("oculto", !["Aprobada", "Parcialmente recibida"].includes(data.status));
      document.getElementById("purchase-cancel-panel").classList.toggle("oculto", !["Borrador", "Aprobada", "Parcialmente recibida"].includes(data.status));
    }
    approve.addEventListener("submit", async e => {
      e.preventDefault(); clear(approve, feedback); renderApproveErrors({});
      if (!current || !valid(approve, feedback)) return;
      const submit = approve.querySelector('[type="submit"]'); submit.disabled = true;
      try {
        const updated = await request(path + "/approve-send", "POST", { revision: current.revision, confirmed: input(approve, "Confirmed").checked });
        render(updated);
        message(feedback, updated.approvedAtUtc ? "Orden aprobada y enviada al proveedor." : "La orden ya estaba aprobada; se conserva la fecha original.", true);
        approve.reset();
      } catch (error) {
        errors(approve, feedback, error);
        renderApproveErrors(error);
      } finally { submit.disabled = false; }
    });
    receive.addEventListener("submit", async e => {
      e.preventDefault(); clear(receive, feedback);
      if (!current || !valid(receive, feedback)) return;
      const submit = receive.querySelector('[type="submit"]'); submit.disabled = true;
      const lines = [...receive.querySelectorAll('input[name$=".QuantityReceived"]')].map((field, index) => ({
        productId: field.dataset.productId,
        quantityReceived: Number(field.value || 0),
        lineIndex: index
      }));
      const body = {
        revision: current.revision,
        supplierDocument: input(receive, "SupplierDocument").value.trim(),
        receptionDate: input(receive, "ReceptionDate").value,
        confirmed: input(receive, "Confirmed").checked,
        lines: lines.map(l => ({ productId: l.productId, quantityReceived: l.quantityReceived }))
      };
      try {
        const result = await request(path + "/receive", "POST", body);
        render(result.order);
        message(feedback, result.message || (result.isDuplicateDocument ? "Documento duplicado: se mantiene la recepción existente." : "Recepción registrada."), true);
        receive.reset();
        input(receive, "ReceptionDate").value = new Date().toISOString().slice(0, 10);
      } catch (error) {
        errors(receive, feedback, error);
      } finally { submit.disabled = false; }
    });
    input(receive, "ReceptionDate").value = new Date().toISOString().slice(0, 10);
    form.addEventListener("submit", async e => { e.preventDefault(); clear(form, feedback); if (!current || !valid(form, feedback)) return; const submit = form.querySelector('[type="submit"]'); submit.disabled = true; try { render(await request(path + "/cancel", "POST", { revision: current.revision, reason: input(form, "Reason").value.trim(), confirmed: input(form, "Confirmed").checked })); message(feedback, "Orden cancelada. Se conserva el historial y el stock registrado.", true); } catch (error) { errors(form, feedback, error); } finally { submit.disabled = false; } });
    render(await request(path));
  }
  const pages = { supplier: supplierPage, inventory: inventoryPage, "purchase-list": purchaseList, "purchase-create": purchaseCreate, "purchase-detail": purchaseDetail };
  Promise.resolve().then(() => pages[root.dataset.page]?.()).catch(error => { const target = root.querySelector('[role="alert"], [role="status"]'); if (target) message(target, error.message || "No se pudo cargar la sección."); });
});
