"use strict";
document.addEventListener("DOMContentLoaded", () => {
  const root = document.getElementById("recommendation-performance");
  if (!root) return;

  const button = document.getElementById("recommendation-performance-refresh");
  const message = document.getElementById("recommendation-performance-message");
  const kpis = document.getElementById("recommendation-performance-kpis");
  const details = document.getElementById("recommendation-performance-details");
  const number = value => new Intl.NumberFormat("es-CR", { maximumFractionDigits: 3 }).format(value || 0);
  const bytes = value => `${new Intl.NumberFormat("es-CR", { maximumFractionDigits: 0 }).format(value || 0)} bytes`;

  const show = (text, ok = false) => {
    message.textContent = text;
    message.className = "feedback " + (ok ? "success" : "error");
    message.focus();
  };

  function draw(data) {
    kpis.replaceChildren();
    details.replaceChildren();

    const values = [
      ["Latencia promedio", `${number(data.averageLatencyMs)} ms`],
      ["Latencia P95", `${number(data.p95LatencyMs)} ms`],
      ["Latencia máxima", `${number(data.maximumLatencyMs)} ms`],
      ["Memoria asignada", bytes(data.allocatedBytes)]
    ];

    values.forEach(([label, value]) => {
      const card = document.createElement("article");
      card.className = "panel";
      const title = document.createElement("strong");
      title.textContent = label;
      const text = document.createElement("p");
      text.textContent = value;
      card.append(title, text);
      kpis.append(card);
    });

    const list = document.createElement("ul");
    const rows = [
      ["Versión de reglas", data.rulesVersion],
      ["Iteraciones", String(data.iterations)],
      ["Candidatos evaluados", String(data.candidateCount)],
      ["Recomendaciones resultantes", String(data.recommendedCount)],
      ["Perfil utilizado", data.profileSummary],
      ["Modo respaldo", data.usedFallbackProfile ? "Sí" : "No"],
      ["Fecha medición (UTC)", data.measuredAtUtc]
    ];
    rows.forEach(([label, value]) => {
      const item = document.createElement("li");
      item.textContent = `${label}: ${value}`;
      list.append(item);
    });
    details.append(list);
  }

  async function load() {
    button.disabled = true;
    try {
      const response = await fetch("/account/recommendations/admin/performance", {
        method: "GET",
        credentials: "same-origin",
        cache: "no-store",
        headers: { Accept: "application/json" }
      });
      if (!response.ok) {
        let error = {};
        try { error = await response.json(); } catch { }
        throw new Error(error.message || "No se pudo ejecutar la evaluación de rendimiento.");
      }
      const data = await response.json();
      draw(data);
      show(data.message || "Evaluación completada.", true);
    } catch (error) {
      show(error.message || "No se pudo cargar el tablero de rendimiento.");
    } finally {
      button.disabled = false;
    }
  }

  button.addEventListener("click", () => void load());
  void load();
});
