(function (root, factory) {
  const api = factory();
  if (typeof module === "object" && module.exports) module.exports = api;
  else root.SistemiAgendaReminders = api;
})(typeof globalThis === "undefined" ? this : globalThis, function () {
  "use strict";

  const offsets = {
    "10 minutos antes": 10 * 60 * 1000,
    "1 hora antes": 60 * 60 * 1000,
    "1 día antes": 24 * 60 * 60 * 1000,
    "3 días antes": 3 * 24 * 60 * 60 * 1000,
  };
  const recoveryWindow = 24 * 60 * 60 * 1000;
  const maxTimeout = 2147480000;

  function plan(task, now = Date.now()) {
    let alert;
    try { alert = typeof task.alerta === "string" ? JSON.parse(task.alerta || "{}") : task.alerta || {}; }
    catch { return null; }
    if (!alert.activa || task.estado === "Completado" || task.estado === "Cancelada") return null;

    const start = Date.parse(task.start);
    if (!Number.isFinite(start)) return null;
    const due = start - (offsets[alert.momento] || 0);
    if (now - due > recoveryWindow) return null;
    return { key: `${task.id}:${start}`, dueAt: Math.max(due, now), delayed: due <= now, activityPassed: start <= now };
  }

  function initialize(config, environment) {
    const env = environment || (typeof window === "undefined" ? null : window);
    if (!env || !env.document) return;

    const uid = String(config.usuarioUid || "usuario");
    const inMemory = new Set();
    const prefix = `sistemi:agenda-alert:${encodeURIComponent(uid)}:`;
    const now = () => env.Date?.now?.() ?? Date.now();
    const alreadyShown = key => {
      if (inMemory.has(key)) return true;
      try { return env.localStorage.getItem(prefix + key) !== null; } catch { return false; }
    };
    const markShown = key => {
      inMemory.add(key);
      try { env.localStorage.setItem(prefix + key, new Date(now()).toISOString()); } catch { /* continúa por esta sesión */ }
    };
    const display = (task, key) => {
      if (alreadyShown(key)) return;
      if (!plan(task, now())) return;
      markShown(key);
      const delayed = Date.parse(task.start) <= now();
      const title = delayed ? `Actividad pendiente: ${task.title}` : `Recordatorio: ${task.title}`;
      const body = task.description || "Tienes una actividad programada en la agenda.";
      try {
        if (env.Notification && env.Notification.permission === "granted") {
          const notification = new env.Notification(title, { body, tag: prefix + key });
          if (task.url) notification.onclick = () => { env.focus(); env.location.assign(task.url); };
          return;
        }
      } catch { /* el navegador puede bloquear notificaciones aunque ya haya permiso */ }
      env.alert(`${title}\n${body}`);
    };
    const schedule = (task, dueAt) => {
      const remaining = dueAt - now();
      if (remaining <= 0) {
        const key = `${task.id}:${Date.parse(task.start)}`;
        const locks = env.navigator?.locks;
        if (locks) locks.request(prefix + key, () => display(task, key)).catch(() => display(task, key));
        else display(task, key);
        return;
      }
      env.setTimeout(() => schedule(task, dueAt), Math.min(remaining, maxTimeout));
    };

    for (const task of config.tareas || []) {
      const timing = plan(task, now());
      if (timing && !alreadyShown(timing.key)) schedule(task, timing.dueAt);
    }

    const button = env.document.querySelector("#agenda-enable-notifications");
    const status = env.document.querySelector("#agenda-notification-status");
    const updateStatus = () => {
      if (!status) return;
      status.textContent = !env.Notification
        ? "Los avisos se muestran con la agenda abierta. Al volver a abrirla se recuperan los vencidos durante las últimas 24 horas."
        : env.Notification.permission === "granted"
          ? "Notifica mientras la agenda está abierta. Al reabrirla se recuperan avisos vencidos durante las últimas 24 horas."
          : env.Notification.permission === "denied"
            ? "El navegador bloqueó los avisos; la agenda seguirá mostrando recordatorios al abrirse."
            : "Activa los avisos del navegador para esta agenda. Al reabrirla se recuperan los vencidos durante las últimas 24 horas.";
      if (button) button.hidden = !env.Notification || env.Notification.permission !== "default";
    };
    button?.addEventListener("click", async () => {
      try { await env.Notification?.requestPermission(); } catch { /* se conserva el aviso dentro de la agenda */ }
      updateStatus();
    });
    updateStatus();
  }

  return { plan, initialize };
});
