const test = require('node:test');
const assert = require('node:assert/strict');
const { plan, initialize } = require('../../backend-dotnet/ControlOperativo.Web/wwwroot/agenda-reminders.js');

const now = Date.parse('2026-11-23T12:00:00Z');
const task = (overrides = {}) => ({
  id: 'task-1', start: '2026-11-23T12:10:00Z', title: 'Revisar cierre', description: '',
  estado: 'Pendiente', alerta: { activa: true, momento: '10 minutos antes' }, ...overrides,
});

test('agenda reconstruye al reabrir un recordatorio vencido recientemente', () => {
  const result = plan(task(), now);
  assert.equal(result.dueAt, now);
  assert.equal(result.delayed, true);
  assert.equal(result.activityPassed, false);
});

test('agenda no repite recordatorios resueltos ni actividades completadas', () => {
  assert.equal(plan(task({ estado: 'Completado' }), now), null);
  assert.equal(plan(task({ estado: 'Cancelada' }), now), null);
  assert.equal(plan(task({ alerta: { activa: false, momento: '10 minutos antes' } }), now), null);
});

test('agenda omite avisos vencidos hace más de 24 horas', () => {
  assert.equal(plan(task({ start: '2026-11-21T12:00:00Z', alerta: { activa: true, momento: 'Al momento' } }), now), null);
});

test('agenda conserva la deduplicación al recargar y separa cuentas en el mismo navegador', () => {
  const values = new Map();
  const alerts = [];
  const makeEnv = () => ({
    Date: { now: () => now },
    document: { querySelector: () => null },
    localStorage: { getItem: key => values.has(key) ? values.get(key) : null, setItem: (key, value) => values.set(key, value) },
    Notification: undefined,
    alert: message => alerts.push(message),
    setTimeout: () => 1,
  });
  initialize({ usuarioUid: 'admin-1', tareas: [task()] }, makeEnv());
  initialize({ usuarioUid: 'admin-1', tareas: [task()] }, makeEnv());
  initialize({ usuarioUid: 'admin-2', tareas: [task()] }, makeEnv());
  assert.equal(alerts.length, 2);
});
