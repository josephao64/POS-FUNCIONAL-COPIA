// Compare the legacy Node report against the same PostgreSQL fixture written by .NET.
// Run only against the ephemeral QA database prepared by deploy-rest.yml.
const { spawn } = require('node:child_process');
const path = require('node:path');
const { signToken } = require('../middleware/authz');

const port = Number(process.env.QA_NODE_PORT || 5055);
const baseUrl = `http://127.0.0.1:${port}`;
const today = new Date(Date.now() - 6 * 60 * 60 * 1000).toISOString().slice(0, 10);
const yesterdayDate = new Date(`${today}T00:00:00Z`);
yesterdayDate.setUTCDate(yesterdayDate.getUTCDate() - 1);
const yesterday = yesterdayDate.toISOString().slice(0, 10);
const server = spawn(process.execPath, ['index.js'], {
  cwd: path.resolve(__dirname, '..'),
  env: { ...process.env, PORT: String(port) },
  stdio: ['ignore', 'ignore', 'pipe'],
});
let serverError = '';
server.stderr.setEncoding('utf8');
server.stderr.on('data', chunk => { serverError = `${serverError}${chunk}`.slice(-4000); });

async function waitForServer() {
  for (let attempt = 0; attempt < 40; attempt += 1) {
    if (server.exitCode !== null) throw new Error(`El backend Node terminó con código ${server.exitCode}.${serverError ? `\n${serverError}` : ''}`);
    try {
      const response = await fetch(`${baseUrl}/api/health`);
      if (response.ok) return;
    } catch { /* espera a que escuche */ }
    await new Promise((resolve) => setTimeout(resolve, 500));
  }
  throw new Error(`El backend Node no inició dentro del tiempo esperado.${serverError ? `\n${serverError}` : ''}`);
}

async function main() {
  await waitForServer();
  const token = signToken({ uid: 'superadmin-prueba', role: 'superadmin', tokenVersion: 0 });
  async function report(desde, hasta, sucursalId) {
    const url = new URL('/api/resultados', baseUrl);
    url.search = new URLSearchParams({ desde, hasta, sucursalId });
    const response = await fetch(url, { headers: { Authorization: `Bearer ${token}` } });
    const body = await response.json();
    if (!response.ok || body.ok !== true) throw new Error(`Reporte Node falló (${response.status}): ${body.message || 'respuesta inválida'}`);
    return body.data;
  }
  function assertTotals(actual, expected, label) {
    for (const [key, value] of Object.entries(expected)) {
      const amount = Number(actual[key]);
      if (Math.abs(amount - value) > 0.001) {
        throw new Error(`${label}: ${key} esperado ${value}, recibido ${amount}.`);
      }
    }
  }

  const branchOne = await report(today, today, 'que-taco-1');
  assertTotals(branchOne.totales, { ventasEfectivo: 30, compras: 8, gastos: 3, totalIngresos: 30, totalEgresos: 11, resultado: 19 }, 'Sucursal 1 · día actual');

  const branchTwo = await report(yesterday, yesterday, 'que-taco-2');
  assertTotals(branchTwo.totales, {
    ventasEfectivo: 40, ventasTarjeta: 20, ventasPedidosYa: 10, otrosIngresos: 5,
    compras: 6, gastos: 4, otrosEgresos: 2, totalIngresos: 75, totalEgresos: 12, resultado: 63,
  }, 'Sucursal 2 · día anterior');
  if (branchTwo.dias.length !== 1 || branchTwo.sucursales.length !== 1
      || branchTwo.controlFel?.total?.ventas !== 70 || branchTwo.controlFel?.total?.fel !== 65
      || branchTwo.controlFel?.total?.diferencia !== 5 || branchTwo.controlFel?.total?.cierres !== 1) {
    throw new Error('Sucursal 2 · agrupación diaria, sucursal o control FEL no coincide con el fixture.');
  }
  if (branchTwo.detalle.some(item => item.tipo === 'Movimiento anulado QA')
      || !branchTwo.detalle.some(item => item.tipo === 'INGRESO MANUAL QA' && item.monto === 5)
      || !branchTwo.detalle.some(item => item.tipo === 'EGRESO MANUAL QA' && item.monto === 2)) {
    const bankDetails = branchTwo.detalle.filter(item => ['otrosIngresos', 'otrosEgresos'].includes(item.clave));
    throw new Error(`Sucursal 2 · movimientos bancarios: se incluyó un anulado o faltó un movimiento registrado. Detalle: ${JSON.stringify(bankDetails)}`);
  }

  const consolidated = await report(yesterday, today, 'all');
  assertTotals(consolidated.totales, {
    ventasEfectivo: 70, ventasTarjeta: 20, ventasPedidosYa: 10, otrosIngresos: 5,
    compras: 14, gastos: 7, otrosEgresos: 2, totalIngresos: 105, totalEgresos: 23, resultado: 82,
  }, 'Consolidado · dos fechas y dos sucursales');
  if (consolidated.dias.length !== 2 || consolidated.sucursales.length !== 2) {
    throw new Error('El reporte consolidado no separó las dos fechas y sucursales del fixture.');
  }
  console.log('OK: Node y .NET concilian los reportes de dos sucursales y dos fechas, incluye pagos parciales/FEL y excluye movimientos anulados.');
}

main().catch((error) => {
  console.error(error);
  process.exitCode = 1;
}).finally(() => server.kill('SIGTERM'));
