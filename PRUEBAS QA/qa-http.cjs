const assert = require('node:assert/strict');
const { spawnSync } = require('node:child_process');
const { randomBytes, randomInt, randomUUID } = require('node:crypto');
const { mkdtempSync, readFileSync, rmdirSync, rmSync, writeFileSync } = require('node:fs');
const { tmpdir } = require('node:os');
const path = require('node:path');
const { performance } = require('node:perf_hooks');
const { setTimeout: delay } = require('node:timers/promises');

const root = path.resolve(__dirname, '..');
const app = 'qa-http-' + randomBytes(5).toString('hex');
const db = app + '-db';
const rabbit = app + '-rabbit';
const database = 'control_operativo_http_test';
const image = process.argv.includes('--imagen-local') ? 'taqueria-local-api:latest' : app;
const ownsImage = image === app;
const onlySmoke = process.argv.includes('--smoke');
const onlyLoad = process.argv.includes('--carga');
const distributedStock = process.argv.includes('--stock-distribuido');
const extendedLoad = process.argv.includes('--carga-extendida');
const massiveLoad = process.argv.includes('--carga-masiva');
const reserveDbConnections = process.argv.includes('--reserva-conexiones');
const withRabbit = process.argv.includes('--rabbit');
const rabbitPassword = 'qa-rabbit-' + randomBytes(12).toString('hex');
const password = 'Qa-Local-Only-9!';
const hash = '$2a$10$N9qnaXhvwcojtPMAC8KCju6QeoYCt6V12LLn5oomGbGDtk3dCca1q';
const username = 'qa-http-admin';
let origin;

function sql(query) {
    return docker(['exec', '-i', db, 'psql', '-qAtX', '-v', 'ON_ERROR_STOP=1', '-U', 'qa', '-d', database], query);
}

function docker(args, input, ignoreFailure = false) {
    const result = spawnSync('docker', args, { cwd: root, input, encoding: 'utf8' });
    if (result.status !== 0 && !ignoreFailure) throw new Error(result.error?.message || result.stderr || result.stdout);
    return result.stdout?.trim();
}

async function waitFor(check, message, attempts = 40) {
    for (let attempt = 0; attempt < attempts; attempt++) {
        if (await check()) return;
        await delay(500);
    }
    throw new Error(message);
}

function session() {
    const cookies = new Map();
    return async (route, { form, ...options } = {}) => {
        const headers = new Headers(options.headers);
        headers.set('Cookie', [...cookies.values()].join('; '));
        const response = await fetch(origin + route, {
            redirect: 'manual', signal: AbortSignal.timeout(10000), ...options, headers,
            ...(form ? { method: 'POST', body: new URLSearchParams(form) } : {})
        });
        for (const header of response.headers.getSetCookie()) {
            const pair = header.split(';', 1)[0];
            cookies.set(pair.split('=', 1)[0], pair);
        }
        return response;
    };
}

async function token(route, send) {
    const response = await send(route);
    assert.equal(response.status, 200, route);
    const value = (await response.text()).match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];
    assert.ok(value, 'El formulario incluye token antifalsificación');
    return value;
}

async function ingresar(send, user) {
    const login = '/cuenta/ingresar';
    const response = await send(login, { form: { Usuario: user, Contrasena: password, __RequestVerificationToken: await token(login, send) } });
    assert.equal(response.status, 302, 'Inicio de sesión de ' + user);
    return response;
}

function venta(operacionId, antiforgery, productoId = 'producto-dotnet') {
    return {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', RequestVerificationToken: antiforgery },
        body: JSON.stringify({ operacionId, formaPago: 'Efectivo', recibido: 10, cliente: '',
            items: [{ productoId, cantidad: 1, precioUnitario: 10 }] })
    };
}

async function comprobarLotesEnMesa(admin, cashier, ordenAnterior, ordenSiguiente) {
    assert.match(ordenSiguiente, /^[\w-]+$/);
    sql(`INSERT INTO zonas_mesas (id,sucursal_id,nombre) VALUES ('qa-zona-produccion','que-taco-1','QA Producción');
        INSERT INTO mesas_configuracion (sucursal_id,habilitado) VALUES ('que-taco-1',true)
          ON CONFLICT (sucursal_id) DO UPDATE SET habilitado=true;
        INSERT INTO mesas (id,sucursal_id,zona_id,codigo,nombre)
          VALUES ('qa-mesa-devolucion','que-taco-1','qa-zona-produccion','QAP01','QA devolución'),
                 ('qa-mesa-venta','que-taco-1','qa-zona-produccion','QAP02','QA venta'),
                 ('qa-mesa-merma','que-taco-1','qa-zona-produccion','QAP03','QA merma');
        UPDATE productos SET requiere_cocina=true WHERE id='qa-hamburguesa';`);

    const antiforgery = await token('/pos', cashier);
    const autorizacion = { usuario: username, password, motivo: 'Prueba de trazabilidad' };
    async function mesas(path, body, expected = 200, method = 'POST') {
        const response = await cashier('/pos/mesas/cuentas/' + path, {
            method, headers: { 'Content-Type': 'application/json', RequestVerificationToken: antiforgery },
            body: JSON.stringify(body)
        });
        assert.equal(response.status, expected, `${path}: ${await response.clone().text()}`);
        return (await response.json()).data;
    }
    async function abrir(mesaId) {
        return await mesas('abrir', { mesaId, operacionId: randomUUID() }, 201);
    }
    async function enviar(cuenta, cantidad) {
        const borrador = await mesas(`${cuenta.id}/pendientes`, { versionEsperada: cuenta.version,
            items: [{ productoId: 'qa-hamburguesa', cantidad, precioUnitario: 10 }] }, 200, 'PUT');
        const solicitud = { versionEsperada: borrador.version, salidaComanda: 'Pantalla', operacionId: randomUUID() };
        return { solicitud, envio: await mesas(`${cuenta.id}/enviar`, solicitud, 201) };
    }
    function verificarSaldos(anterior, siguiente, existencia) {
        assert.equal(sql(`SELECT concat_ws('|',
            (SELECT disponible FROM inventario_sucursal_lotes WHERE id='${ordenAnterior}'),
            (SELECT disponible FROM inventario_sucursal_lotes WHERE id='${ordenSiguiente}'),
            (SELECT cantidad FROM inventario_existencias WHERE sucursal_id='que-taco-1' AND producto_id='qa-tortita'));`),
            `${anterior}|${siguiente}|${existencia}`);
    }

    const devolucion = await abrir('qa-mesa-devolucion');
    const primerEnvio = await enviar(devolucion, 18);
    const enviado = primerEnvio.envio.cuenta.items[0];
    verificarSaldos('0.000', '9.000', '9.000');
    const replay = await mesas(`${devolucion.id}/enviar`, primerEnvio.solicitud);
    assert.equal(replay.envio.id, primerEnvio.envio.envio.id);
    verificarSaldos('0.000', '9.000', '9.000');
    const cancelarItem = { itemId: enviado.id, versionEsperada: primerEnvio.envio.cuenta.version,
        solicitarReversionFisica: true, motivo: 'Cancelar antes de preparar', autorizacion, operacionId: randomUUID() };
    const revertida = await mesas(`${devolucion.id}/cancelar-item`, cancelarItem);
    assert.equal(revertida.items[0].accionConsumoCancelacion, 'ReversionFisica');
    await mesas(`${devolucion.id}/cancelar-item`, cancelarItem);
    verificarSaldos('17.000', '10.000', '27.000');
    assert.equal(sql(`SELECT count(*) FROM inventario_movimientos WHERE cuenta_mesa_item_id=${enviado.id}
          AND tipo='Devolucion' AND cantidad=18 AND observacion ILIKE '%${ordenAnterior}%' AND observacion ILIKE '%${ordenSiguiente}%';`), '1');

    const ventaMesa = await abrir('qa-mesa-venta');
    const segundoEnvio = (await enviar(ventaMesa, 18)).envio;
    const cobro = { versionEsperada: segundoEnvio.cuenta.version, formaPago: 'Efectivo', recibido: 180, operacionId: randomUUID() };
    const cobrada = await mesas(`${ventaMesa.id}/cobrar`, cobro, 201);
    const cobroRepetido = await mesas(`${ventaMesa.id}/cobrar`, cobro);
    assert.equal(cobroRepetido.venta.id, cobrada.venta.id);
    verificarSaldos('0.000', '9.000', '9.000');
    assert.equal(sql(`SELECT concat_ws('|', costo_unitario, consumo_snapshot->0->'lotes'->0->>'id',
          (consumo_snapshot->0->'lotes'->0->>'cantidad')::numeric(14,3), consumo_snapshot->0->'lotes'->1->>'id',
          (consumo_snapshot->0->'lotes'->1->>'cantidad')::numeric(14,3))
        FROM pos_venta_items WHERE venta_id='${cobrada.venta.id}';`),
        `4.8951|${ordenAnterior}|17.000|${ordenSiguiente}|1.000`);

    const merma = await abrir('qa-mesa-merma');
    const iniciado = (await enviar(merma, 1)).envio;
    sql(`UPDATE comandas SET estado='En proceso' WHERE id='${iniciado.comandaId}';`);
    const segundaRonda = (await enviar(iniciado.cuenta, 2)).envio;
    const cancelada = await mesas(`${merma.id}/cancelar`, { versionEsperada: segundaRonda.cuenta.version,
        solicitarReversionFisicaNoPreparados: true, motivo: 'Cancelar ronda QA', autorizacion, operacionId: randomUUID() });
    assert.deepEqual(cancelada.items.map(x => x.accionConsumoCancelacion).sort(), ['Merma', 'ReversionFisica']);
    verificarSaldos('0.000', '8.000', '8.000');
    assert.equal(sql(`SELECT count(*) FROM inventario_movimientos WHERE referencia='${merma.id}' AND tipo='Devolucion';`), '1');

    const kardex = await admin('/productos?inventario=true&sucursalId=que-taco-1&q=' + ordenSiguiente);
    assert.equal(kardex.status, 200);
    const textoHtml = html => html.replace(/&#x([\da-f]+);/gi, (_, hex) => String.fromCodePoint(parseInt(hex, 16)));
    const kardexHtml = textoHtml(await kardex.text());
    assert.match(kardexHtml, /Merma por cancelación: Cancelar ronda QA/i);
    assert.match(kardexHtml, /Reversión física autorizada/i);
    const historial = await admin('/productos/qa-tortita/inventario?sucursalId=que-taco-1&q=' + ordenSiguiente);
    assert.equal(historial.status, 200);
    assert.match(textoHtml(await historial.text()), /Merma por cancelación: Cancelar ronda QA/i);
    console.log('OK trazabilidad en mesas: FIFO entre lotes, costo de venta, reintentos, devolución al lote agotado y merma en Kardex.');
}

async function cajaNegra() {
    const send = session();

    const unauthenticated = await send('/productos');
    assert.equal(unauthenticated.status, 302);
    assert.match(unauthenticated.headers.get('location'), /\/cuenta\/ingresar/);
    const login = '/cuenta/ingresar';
    const wrong = await send(login, { form: { Usuario: 'qa-inexistente', Contrasena: password, __RequestVerificationToken: await token(login, send) } });
    assert.equal(wrong.status, 200);
    assert.match(await wrong.text(), /Usuario o contrase(?:ñ|&#xF1;)a incorrectos/i);
    const signedIn = await ingresar(send, username);
    assert.match(signedIn.headers.get('location'), /\/usuarios(?:$|[?#])/);
    console.log('OK caja negra: acceso anónimo, credenciales inválidas y acceso de admin.');
    const comprasHtml = await (await send('/compras')).text();
    assert.match(comprasHtml, /src="\/cg-actions\.js/);
    const comprasModalScript = await send('/cg-actions.js');
    assert.equal(comprasModalScript.status, 200);
    const comprasModalScriptText = await comprasModalScript.text();
    assert.match(comprasModalScriptText, /completeModal\(success\.textContent\.trim\(\)\)/);
    assert.match(comprasModalScriptText, /sessionStorage\.setItem\('cg-modal-success'.*?close\(\);\s*window\.location\.reload\(\)/s);
    console.log('OK compras y gastos: el formulario embebido cierra el modal padre y recarga el historial tras guardar.');
    const field = (html, name) => html.match(new RegExp('<input\\b[^>]*\\bname="' + name + '"[^>]*>'))?.[0];
    for (const url of ['/proveedores/nuevo', '/proveedores/nuevo-rapido', '/proveedores/nuevo-rapido/modal']) {
        const page = await send(url);
        assert.equal(page.status, 200);
        const html = await page.text();
        const fields = url === '/proveedores/nuevo' ? ['vendor_entry_a7', 'vendor_entry_d2', 'vendor_entry_f5'] : ['Nombre'];
        for (const name of fields) {
            const input = field(html, name);
            assert.match(input, /autocomplete="off"/);
            assert.ok(!/\bvalue="[^"]+"/.test(input), name + ' inicia vacío');
        }
    }
    const providerDirectory = await send('/proveedores');
    assert.match(await providerDirectory.text(), /data-provider-create-open[^>]+data-modal-url="\/proveedores\/nuevo\/modal"/);
    const providerModal = await send('/proveedores/nuevo/modal');
    assert.equal(providerModal.status, 200);
    const providerModalHtml = await providerModal.text();
    const providerToken = providerModalHtml.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)?.[1];
    assert.ok(providerToken, 'El formulario modal del proveedor incluye token antifalsificación');
    for (const name of ['vendor_entry_a7', 'vendor_entry_b4', 'vendor_entry_c9', 'vendor_entry_d2', 'vendor_entry_e8', 'vendor_entry_f5']) {
        const input = field(providerModalHtml, name);
        assert.match(input, /autocomplete="sistemi-provider-entry"/);
        assert.ok(!/\bvalue="[^"]+"/.test(input), name + ' inicia vacío dentro del modal');
    }
    const missingProviderName = await send('/proveedores/nuevo', { form: {
        vendor_entry_e8: 'Contacto escrito antes de validar',
        DiasCredito: '0', Activo: 'true', __RequestVerificationToken: providerToken
    }, headers: { 'X-Requested-With': 'XMLHttpRequest' } });
    assert.equal(missingProviderName.status, 422);
    const providerErrors = await missingProviderName.text();
    assert.match(field(providerErrors, 'vendor_entry_a7'), /autocomplete="sistemi-provider-entry"/);
    assert.match(field(providerErrors, 'vendor_entry_e8'), /Contacto escrito antes de validar/);
    const providerCreate = await send('/proveedores/nuevo', { form: {
        vendor_entry_a7: 'Proveedor modal QA', vendor_entry_b4: 'Proveedor modal comercial', vendor_entry_c9: 'QA-MODAL-001',
        vendor_entry_d2: '55550001', vendor_entry_e8: 'Contacto modal QA', vendor_entry_f5: 'Dirección modal QA',
        DiasCredito: '0', Observaciones: '', Activo: 'true', __RequestVerificationToken: providerToken
    }, headers: { 'X-Requested-With': 'XMLHttpRequest', Accept: 'application/json' } });
    if (!providerCreate.ok) assert.fail(await providerCreate.text());
    const createdProvider = await providerCreate.json();
    assert.equal(createdProvider.nombre, 'Proveedor modal QA');
    assert.equal(sql(`SELECT count(*) FROM proveedores WHERE id='${createdProvider.id}';`), '1', 'El alta modal debe persistir un proveedor');
    assert.equal(sql(`SELECT count(*) FROM proveedores WHERE id='${createdProvider.id}' AND telefono='55550001' AND direccion='DIRECCIÓN MODAL QA';`), '1',
        `El modal debe persistir teléfono y dirección. Valores guardados: ${sql(`SELECT telefono || '|' || direccion FROM proveedores WHERE id='${createdProvider.id}';`)}`);
    const catalogueForm = await (await send('/productos/nuevo')).text();
    assert.match(field(catalogueForm, 'Nombre'), /autocomplete="off"/);
    const loginHtml = await (await session()('/cuenta/ingresar')).text();
    assert.match(field(loginHtml, 'Usuario'), /autocomplete="username"/);
    assert.match(field(loginHtml, 'Contrasena'), /autocomplete="current-password"/);
    console.log('OK proveedores: alta modal persiste los campos mapeados y evita nombres de autocompletado del navegador; credenciales login conservadas.');

    const forbidden = await send('/inventario/tomas?sucursalId=que-taco-2');
    assert.ok(forbidden.status === 403 || (forbidden.status === 302 && /denegado/.test(forbidden.headers.get('location'))));
    const create = '/inventario/tomas/crear';
    const page = '/inventario/tomas?sucursalId=que-taco-1';
    const data = { Nombre: 'Conteo QA caja negra', SucursalId: 'que-taco-1', Categoria: '' };
    assert.equal((await send(create, { form: data })).status, 400);
    const created = await send(create, { form: { ...data, __RequestVerificationToken: await token(page, send) } });
    assert.equal(created.status, 302);
    const detailPath = created.headers.get('location');
    assert.match(detailPath, /^\/inventario\/tomas\/[^/?]+$/);
    const detail = await send(detailPath);
    assert.equal(detail.status, 200);
    assert.match(await detail.text(), /conteo qa caja negra/i);
    const list = await send(page);
    assert.equal(list.status, 200);
    assert.match(await list.text(), /conteo qa caja negra/i);
    const tomaId = detailPath.split('/').at(-1);
    assert.match(tomaId, /^[\w-]+$/);
    assert.equal(sql(`SELECT count(*) FROM bitacora WHERE entidad_id='${tomaId}' AND usuario_uid='${username}'
        AND sucursal_id='que-taco-1' AND accion='Crear toma' AND resultado='Exitoso';`), '1');
    const itemId = sql(`SELECT id FROM inventario_toma_items WHERE toma_id='${tomaId}' AND producto_id='producto-dotnet';`);
    assert.match(itemId, /^[\w-]+$/);
    const started = await send(`${detailPath}/iniciar/${itemId}`, { form: { __RequestVerificationToken: await token(detailPath, send) } });
    assert.equal(started.status, 302);
    assert.equal(sql(`SELECT revision FROM inventario_toma_items WHERE id='${itemId}';`), '1');
    assert.equal(sql(`SELECT count(*) FROM bitacora WHERE entidad_id='${tomaId}' AND usuario_uid='${username}'
        AND sucursal_id='que-taco-1' AND accion='Iniciar conteo' AND resultado='Exitoso';`), '1');
    console.log('OK caja negra: sucursal ajena bloqueada, POST sin token rechazado y toma creada y visible.');
    const cashier = session();
    await ingresar(cashier, 'cajero-prueba');
    const legacyClose = await cashier('/caja/cerrar', { form: {
        AperturaId: 'turno-prueba', DejaEnCaja: '0', TotalFel: '0', ConfirmoCompras: 'true', ConfirmoGastos: 'true',
        __RequestVerificationToken: await token('/pos', cashier)
    } });
    assert.equal(legacyClose.status, 302);
    assert.equal(legacyClose.headers.get('location'), '/pos?operation=cerrar');
    assert.equal(sql("SELECT estado FROM aperturas WHERE id='turno-prueba';"), 'Abierto');
    const saleId = randomUUID();
    const options = venta(saleId, await token('/pos', cashier));
    if (withRabbit) docker(['stop', rabbit]);
    const sale = await cashier('/pos/ventas', options);
    assert.equal(sale.status, 201, await sale.clone().text());
    const saleData = (await sale.json()).data;
    assert.match(saleData.id, /^[\w-]+$/);
    assert.match(saleData.fechaComprobante, /^\d{2}\/\d{2}\/\d{4} \d{2}:\d{2}$/);
    sql(`UPDATE pos_ventas SET created_at='2026-12-08 05:30:00+00' WHERE id='${saleData.id}';`);
    const fechaComprobante = '07/12/2026 23:30';
    const repeated = await cashier('/pos/ventas', options);
    assert.equal(repeated.status, 200);
    const repeatedData = (await repeated.json()).data;
    assert.equal(repeatedData.id, saleData.id);
    assert.equal(repeatedData.fechaComprobante, fechaComprobante);
    const reprint = await send(`/ventas/${saleData.id}/imprimir`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', RequestVerificationToken: await token('/ventas', send) },
        body: JSON.stringify({ modo: 'Navegador' })
    });
    assert.equal(reprint.status, 200);
    const reprintData = await reprint.json();
    assert.equal(reprintData.usarNavegador, true);
    assert.equal(reprintData.venta.fechaComprobante, fechaComprobante);
    console.log('OK comprobantes: POS y reimpresión conservan la fecha de Guatemala al cruzar medianoche UTC.');
    if (withRabbit) {
        const pdf = `/ventas/${saleData.id}/ticket.pdf`;
        const pending = await cashier(pdf);
        assert.equal(pending.status, 202, 'La venta debe quedar guardada aunque RabbitMQ esté detenido');
        assert.equal(pending.headers.get('retry-after'), '2');
        assert.equal(sql(`SELECT count(*) FROM pos_tickets_pdf WHERE venta_id='${saleData.id}' AND pdf IS NULL;`), '1');
        assert.equal((await session()(pdf)).status, 302, 'La descarga requiere sesión');
        const otherCashier = session();
        await ingresar(otherCashier, 'cajero-controles');
        assert.equal((await otherCashier(pdf)).status, 404, 'El PDF se limita al dueño de la venta y a administración autorizada');
        docker(['start', rabbit]);
        await waitFor(async () => {
            const response = await cashier(pdf);
            if (response.status === 202) return false;
            assert.equal(response.status, 200);
            assert.match(response.headers.get('content-type'), /^application\/pdf/);
            assert.match(response.headers.get('content-disposition'), new RegExp(`ticket-${saleData.numero}\\.pdf`));
            const body = Buffer.from(await response.arrayBuffer());
            assert.ok(body.length > 1000, 'El PDF contiene un documento renderizado');
            assert.equal(body.subarray(0, 5).toString(), '%PDF-');
            const pdfDir = mkdtempSync(path.join(tmpdir(), 'sistemi-qa-pdf-'));
            const pdfPath = path.join(pdfDir, 'ticket.pdf');
            const textPath = path.join(pdfDir, 'ticket.txt');
            try {
                writeFileSync(pdfPath, body);
                const extracted = spawnSync('pdftotext', [pdfPath, textPath], { encoding: 'utf8' });
                if (extracted.error?.code !== 'ENOENT') {
                    assert.equal(extracted.status, 0, extracted.stderr);
                    assert.ok(readFileSync(textPath, 'utf8').includes(fechaComprobante), 'El PDF debe conservar la fecha de Guatemala');
                    console.log('OK PDF: la hora y el día coinciden con el ticket del POS.');
                }
            } finally {
                rmSync(textPath, { force: true });
                rmSync(pdfPath, { force: true });
                rmdirSync(pdfDir);
            }
            return true;
        }, 'RabbitMQ no completó el ticket después de reiniciar');
        assert.equal((await otherCashier(pdf)).status, 404, 'El PDF generado sigue restringido');
        assert.equal((await send(pdf)).status, 200, 'El administrador de la misma sucursal puede descargar el PDF');
        assert.equal(sql(`SELECT count(*) FROM pos_tickets_pdf WHERE venta_id='${saleData.id}' AND pdf IS NOT NULL;`), '1');
        console.log('OK RabbitMQ: cobro y reintento con broker detenido, recuperación de un solo PDF y permisos comprobados.');
    }
    const context = await cashier('/pos/contexto');
    assert.equal(context.status, 200);
    assert.equal(sql(`SELECT count(*) FROM pos_ventas WHERE operacion_id = '${saleId}';`), '1');
    assert.equal(sql("SELECT cantidad FROM inventario_existencias WHERE sucursal_id='que-taco-1' AND producto_id='producto-dotnet';"), '1.000');
    assert.equal(sql(`SELECT count(*) FROM bitacora WHERE entidad_id='${saleData.id}' AND usuario_uid='cajero-prueba'
        AND sucursal_id='que-taco-1' AND accion='Registrar venta' AND resultado='Exitoso';`), '1');
    const failedSaleId = randomUUID();
    const failedSale = venta(failedSaleId, options.headers.RequestVerificationToken);
    failedSale.body = JSON.stringify({ ...JSON.parse(failedSale.body), recibido: 0 });
    const saleEvents = sql("SELECT count(*) FROM bitacora WHERE modulo='POS' AND accion='Registrar venta';");
    assert.equal((await cashier('/pos/ventas', failedSale)).status, 400);
    assert.equal(sql(`SELECT count(*) FROM pos_ventas WHERE operacion_id='${failedSaleId}';`), '0');
    assert.equal(sql("SELECT count(*) FROM bitacora WHERE modulo='POS' AND accion='Registrar venta';"), saleEvents);
    assert.equal(sql("SELECT cantidad FROM inventario_existencias WHERE sucursal_id='que-taco-1' AND producto_id='producto-dotnet';"), '1.000');
    console.log('OK caja negra: venta registrada, consultable e idempotente con descuento de inventario.');
    const userForm = { Usuario: 'qa-cajero-nuevo', Rol: 'viewer', Password: password, DebeCambiarContrasena: 'false' };
    const newUser = '/usuarios/nuevo';
    assert.equal((await send(newUser, { form: { ...userForm, __RequestVerificationToken: await token(newUser, send) } })).status, 302);
    const users = await send('/usuarios?q=qa-cajero-nuevo');
    assert.equal(users.status, 200);
    assert.match(await users.text(), /qa-cajero-nuevo/i);
    await send(newUser, { form: { ...userForm, __RequestVerificationToken: await token(newUser, send) } });
    assert.equal(sql(`SELECT count(*) FROM usuarios WHERE lower(username)='qa-cajero-nuevo';`), '1');
    assert.equal(sql(`SELECT count(*) FROM usuario_auditoria a JOIN usuarios u ON u.uid=a.usuario_uid
        WHERE lower(u.username)='qa-cajero-nuevo' AND u.sucursal_id='que-taco-1'
        AND a.actor_uid='${username}' AND a.accion='creado';`), '1');
    const userId = sql("SELECT uid FROM usuarios WHERE lower(username)='qa-cajero-nuevo';");
    assert.match(userId, /^[\w-]+$/);
    const secondCashier = session();
    await ingresar(secondCashier, userForm.Usuario);
    const openCash = '/caja/abrir';
    const openingForm = {
        TurnoId: 'dia', SucursalId: 'que-taco-1', EfectivoInicial: '25',
        __RequestVerificationToken: await token(openCash, secondCashier)
    };
    const openedCash = await secondCashier(openCash, { form: openingForm });
    assert.equal(openedCash.status, 302, 'El segundo cajero puede abrir en el mismo turno y sucursal');
    const cashContexts = await Promise.all([cashier('/pos/contexto'), secondCashier('/pos/contexto')]);
    const openingIds = await Promise.all(cashContexts.map(async response => {
        assert.equal(response.status, 200);
        return (await response.json()).data.aperturaId;
    }));
    assert.equal(openingIds[0], 'turno-prueba');
    assert.match(openingIds[1], /^[\w-]+$/);
    assert.notEqual(openingIds[1], openingIds[0]);
    assert.equal((await secondCashier(openCash, { form: openingForm })).status, 302);
    assert.equal(sql(`SELECT count(*) FROM aperturas WHERE usuario_uid='${userId}'
        AND sucursal_id='que-taco-1' AND turno_id='dia';`), '1');
    console.log('OK caja negra: dos cajeros mantienen cajas independientes en la misma sucursal y turno.');
    const closeToken = await token('/pos', secondCashier);
    const closeOptions = {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', RequestVerificationToken: closeToken },
        body: JSON.stringify({ aperturaId: openingIds[1], efectivoContado: 20, dejaEnCaja: 5, totalFel: 0,
            confirmoCompras: true, confirmoGastos: true, confirmoArqueo: true,
            denominaciones: [{ tipo: 'Billete', valor: 20, cantidad: 1 }] })
    };
    const closed = await secondCashier('/pos/caja/cerrar', closeOptions);
    assert.equal(closed.status, 200, await closed.clone().text());
    const closeReport = (await closed.json()).data.reporte;
    assert.equal(closeReport.efectivoContado, 20);
    assert.equal(closeReport.efectivoEsperado, 25);
    assert.equal(closeReport.diferencia, -5);
    assert.equal(closeReport.efectivoLiquidar, 15);
    assert.equal(sql(`SELECT count(*) FROM cierres WHERE apertura_id='${openingIds[1]}';`), '1');
    assert.equal((await secondCashier('/pos/caja/cerrar', closeOptions)).status, 400);
    assert.equal(sql(`SELECT count(*) FROM cierres WHERE apertura_id='${openingIds[1]}';`), '1');
    console.log('OK cierre HTTP: arqueo obligatorio, entrega física menos fondo, faltante separado y doble cierre rechazado.');

    const createProduct = '/productos/nuevo';
    const prepared = { Nombre: 'Preparado QA HTTP', Unidad: 'Unidad', Tipo: 'Transformado',
        PrecioVenta: '10', Rendimiento: '1', ModoConsumo: 'venta', StockMinimo: 'ignorar' };
    assert.equal((await send(createProduct, { form: { ...prepared,
        __RequestVerificationToken: await token(createProduct, send) } })).status, 302);
    const preparedId = sql("SELECT id FROM productos WHERE nombre ILIKE 'Preparado QA HTTP';");
    assert.match(preparedId, /^[\w-]+$/);
    const editProduct = '/productos/' + preparedId + '/editar';
    assert.equal((await send(editProduct, { form: { ...prepared, StockMinimo: '-1',
        __RequestVerificationToken: await token(editProduct, send) } })).status, 302);
    assert.equal(sql(`SELECT stock_minimo FROM productos WHERE id='${preparedId}';`), '0.000');
    console.log('OK catálogo: alta y edición de un preparado ignoran el stock mínimo enviado.');

    sql(`INSERT INTO proveedores (id, nombre) VALUES ('qa-compra', 'Proveedor QA compras');
        INSERT INTO productos (id, nombre, unidad, categoria, activo, vendible, tipo)
        VALUES ('qa-insumo-compra', 'Insumo QA compras', 'Unidad', 'QA', true, false, 'Insumo'),
               ('qa-inactivo-compra', 'Inactivo QA compras', 'Unidad', 'QA', false, true, 'NoTransformado');`);
    const purchaseUrl = '/compras/nueva?sucursalId=que-taco-1';
    const purchasePage = await send(purchaseUrl);
    assert.equal(purchasePage.status, 200);
    const purchaseHtml = await purchasePage.text();
    for (const id of ['producto-dotnet', 'qa-insumo-compra']) {
        assert.ok(purchaseHtml.includes('<option value="' + id + '"'));
    }
    for (const id of [preparedId, 'qa-inactivo-compra']) {
        assert.ok(!purchaseHtml.includes('<option value="' + id + '"'));
        const rejected = await send(purchaseUrl, { form: {
            SucursalId: 'que-taco-1', ProveedorId: 'qa-compra', Tipo: 'Crédito', Documento: 'QA-COMPRA-INVALIDA',
            'Items[0].ProductoId': id, 'Items[0].Cantidad': '1', 'Items[0].PrecioUnitario': '10',
            __RequestVerificationToken: await token(purchaseUrl, send)
        } });
        assert.equal(rejected.status, 200);
        assert.match(await rejected.text(), /productos de venta directa activos que se compran a proveedores/);
    }
    assert.equal(sql("SELECT count(*) FROM compras WHERE documento='QA-COMPRA-INVALIDA';"), '0');
    console.log('OK compras: el selector admite insumos y productos directos, y el servidor rechaza preparados e inactivos.');

    sql(`INSERT INTO productos (id,nombre,unidad,categoria,activo,vendible,tipo,precio_venta)
        VALUES ('qa-tortita','Tortita QA','Unidad','QA',true,false,'Insumo',0),
               ('qa-hamburguesa','Hamburguesa QA','Unidad','QA',true,true,'Transformado',10);
        INSERT INTO recetas (id,producto_id,nombre,codigo,rendimiento,modo_consumo,activa,es_subreceta)
        VALUES ('qa-receta-tortita','qa-tortita','Tortita QA','SUB-PROD-QA',20,'produccion',true,true),
               ('qa-receta-hamburguesa','qa-hamburguesa','Hamburguesa QA','REC-PROD-QA',1,'venta',true,false);
        INSERT INTO receta_ingredientes (receta_id,producto_id,cantidad)
        VALUES ('qa-receta-tortita','qa-insumo-compra',2), ('qa-receta-hamburguesa','qa-tortita',1);`);
    for (const [code, qty, cost] of [['QA-LOTE-A', '1.2', '40'], ['QA-LOTE-B', '2', '50']]) {
        const purchase = await send(purchaseUrl, { form: {
            SucursalId: 'que-taco-1', ProveedorId: 'qa-compra', Tipo: 'Crédito', Documento: code,
            'Items[0].ProductoId': 'qa-insumo-compra', 'Items[0].Cantidad': qty, 'Items[0].PrecioUnitario': cost,
            'Items[0].CodigoLote': code, __RequestVerificationToken: await token(purchaseUrl, send)
        } });
        assert.equal(purchase.status, 302, await purchase.text());
    }
    const recipesPage = await send('/productos/recetas?seccion=subrecetas&sucursalId=que-taco-1&visibilidad=todos');
    assert.equal(recipesPage.status, 200);
    const recipesHtml = await recipesPage.text();
    const prepareLink = recipesHtml.match(/<a\b[^>]*\bhref="([^"]*recetaId=qa-receta-tortita[^"]*)"[^>]*>Preparar<\/a>/u);
    assert.ok(prepareLink, 'La receta muestra el acceso Preparar a la nueva orden');
    const productionPage = prepareLink[1].replaceAll('&amp;', '&');
    const prepareUrl = new URL(productionPage, origin);
    assert.equal(prepareUrl.pathname, '/inventario/produccion');
    assert.equal(prepareUrl.searchParams.get('sucursalId'), 'que-taco-1');
    assert.equal(prepareUrl.searchParams.get('recetaId'), 'qa-receta-tortita');
    assert.match(prepareUrl.searchParams.get('nueva') ?? '', /^true$/i);
    const prepHtml = await (await send(productionPage)).text();
    assert.match(prepHtml, /<option value="qa-receta-tortita" selected/);
    assert.match(prepHtml, /<input name="Cantidad"[^>]* value="20"/);
    const oldProduction = await send('/productos/recetas?seccion=produccion&sucursalId=que-taco-1&recetaId=qa-receta-tortita');
    assert.equal(oldProduction.status, 302);
    assert.equal(new URL(oldProduction.headers.get('location'), origin).searchParams.get('recetaId'), 'qa-receta-tortita');
    const forbiddenProduction = await send('/inventario/produccion?sucursalId=que-taco-2');
    assert.ok(forbiddenProduction.status === 403 ||
        (forbiddenProduction.status === 302 && /denegado/.test(forbiddenProduction.headers.get('location'))));
    const productionId = randomUUID();
    const plan = { OperacionId: productionId, SucursalId: 'que-taco-1', RecetaId: 'qa-receta-tortita', Cantidad: '20',
        __RequestVerificationToken: await token(productionPage, send) };
    const createProduction = '/productos/recetas/produccion/nueva';
    assert.equal((await send(createProduction, { form: plan })).status, 302);
    assert.equal((await send(createProduction, { form: plan })).status, 302);
    assert.equal(sql(`SELECT count(*) FROM ordenes_produccion WHERE id='${productionId}';`), '1');
    assert.equal(sql(`SELECT count(*) FROM inventario_movimientos WHERE referencia='${productionId}';`), '0');
    sql("UPDATE recetas SET version=2, rendimiento=30 WHERE id='qa-receta-tortita';");
    const closePage = '/inventario/produccion?sucursalId=que-taco-1&orden=' + productionId;
    const closeHtml = await (await send(closePage)).text();
    assert.match(closeHtml, /Existencia registrada/);
    assert.match(closeHtml, /<td>3\.2 Unidad<\/td>/i);
    const closeProduction = '/productos/recetas/produccion/' + productionId + '/completar';
    const close = { SucursalId: 'que-taco-1', CantidadProducida: '18', Merma: '0.2', UnidadMerma: 'kg',
        MotivoMerma: 'Recorte pesado', 'Consumos[0].ProductoId': 'qa-insumo-compra', 'Consumos[0].Cantidad': '2',
        __RequestVerificationToken: await token(closePage, send) };
    const shortage = await send(closeProduction, { form: { ...close, 'Consumos[0].Cantidad': '9' } });
    assert.equal(shortage.status, 200);
    assert.match(await shortage.text(), /Existencia insuficiente/);
    assert.equal(sql(`SELECT estado FROM ordenes_produccion WHERE id='${productionId}';`), 'Pendiente');
    sql(`CREATE FUNCTION qa_bloquear_produccion() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN RAISE EXCEPTION 'QA: escritura de producción interrumpida'; END; $$;
        CREATE TRIGGER qa_bloquear_produccion BEFORE INSERT ON inventario_movimientos FOR EACH ROW
        WHEN (NEW.tipo = 'ProduccionEntrada') EXECUTE FUNCTION qa_bloquear_produccion();`);
    try {
        assert.equal((await send(closeProduction, { form: close })).status, 500);
        assert.equal(sql(`SELECT estado FROM ordenes_produccion WHERE id='${productionId}';`), 'Pendiente');
        assert.equal(sql(`SELECT count(*) FROM inventario_movimientos WHERE referencia='${productionId}';`), '0');
        assert.equal(sql("SELECT sum(disponible) FROM inventario_sucursal_lotes WHERE producto_id='qa-insumo-compra';"), '3.200');
    } finally {
        sql('DROP TRIGGER qa_bloquear_produccion ON inventario_movimientos; DROP FUNCTION qa_bloquear_produccion();');
    }
    const completed = await send(closeProduction, { form: close });
    assert.equal(completed.status, 302, await completed.text());
    assert.equal((await send(closeProduction, { form: close })).status, 200, 'Un segundo cierre muestra que la orden ya fue procesada');
    const finishedProductionHtml = await (await send(closePage)).text();
    assert.match(finishedProductionHtml, /Recorte pesado/);
    const kardexLink = finishedProductionHtml.match(/href="([^"]+)"[^>]*>Rastrear lote en Kardex<\/a>/);
    assert.ok(kardexLink, 'La orden completada enlaza al Kardex');
    assert.equal(new URL(kardexLink[1].replaceAll('&amp;', '&'), origin).searchParams.get('q'), productionId);
    assert.equal(sql(`SELECT concat_ws('|', estado, cantidad_producida, cierre_snapshot->>'costoTotal',
        cierre_snapshot->>'costoUnitario', cierre_snapshot->>'versionReceta', cierre_snapshot->>'merma')
        FROM ordenes_produccion WHERE id='${productionId}';`), 'Completada|18.000|88.0000|4.8889|1|0.2');
    assert.equal(sql("SELECT string_agg(disponible::text, '|' ORDER BY codigo) FROM inventario_sucursal_lotes WHERE producto_id='qa-insumo-compra';"), '0.000|1.200');
    assert.equal(sql(`SELECT string_agg(cantidad::text, '|' ORDER BY tipo) FROM inventario_movimientos WHERE referencia='${productionId}';`), '18.000|-2.000');
    const burger = await cashier('/pos/ventas', venta(randomUUID(), await token('/pos', cashier), 'qa-hamburguesa'));
    assert.equal(burger.status, 201, await burger.clone().text());
    const burgerId = (await burger.json()).data.id;
    assert.equal(sql(`SELECT consumo_snapshot->0->'lotes'->0->>'id' FROM pos_venta_items WHERE venta_id='${burgerId}';`), productionId);
    assert.equal(sql(`SELECT disponible FROM inventario_sucursal_lotes WHERE orden_id='${productionId}';`), '17.000');
    assert.equal(sql("SELECT cantidad FROM inventario_existencias WHERE producto_id='qa-insumo-compra' AND sucursal_id='que-taco-1';"), '1.200');
    const raceIds = [randomUUID(), randomUUID()];
    for (const id of raceIds) {
        assert.equal((await send(createProduction, { form: { ...plan, OperacionId: id, Cantidad: '10' } })).status, 302);
    }
    const pendingPath = id => '/productos/recetas/produccion/' + id + '/completar';
    const nextClose = { ...close, CantidadProducida: '10', Merma: '0', UnidadMerma: '', MotivoMerma: '',
        'Consumos[0].Cantidad': '1' };
    sql("UPDATE inventario_sucursal_lotes SET fecha_vencimiento=(current_timestamp AT TIME ZONE 'America/Guatemala')::date-1 WHERE codigo='QA-LOTE-B';");
    const expired = await send(pendingPath(raceIds[0]), { form: nextClose });
    assert.equal(expired.status, 200, 'El cierre de una orden con lotes vencidos queda pendiente');
    assert.match(await expired.text(), /lotes vigentes/);
    sql("UPDATE inventario_sucursal_lotes SET fecha_vencimiento=NULL WHERE codigo='QA-LOTE-B';");
    const concurrent = await Promise.all(raceIds.map(id => send(pendingPath(id), { form: nextClose })));
    assert.deepEqual(concurrent.map(x => x.status).sort(), [200, 302]);
    assert.equal(sql("SELECT cantidad FROM inventario_existencias WHERE producto_id='qa-insumo-compra' AND sucursal_id='que-taco-1';"), '0.200');
    assert.equal(sql("SELECT disponible FROM inventario_sucursal_lotes WHERE codigo='QA-LOTE-B';"), '0.200');
    console.log('OK producción HTTP: compra, FIFO, vencimiento, merma, costo, reversión, concurrencia, receta congelada y venta del lote.');

    const restockOrder = sql(`SELECT id FROM inventario_sucursal_lotes WHERE producto_id='qa-tortita' AND id<>'${productionId}';`);
    await comprobarLotesEnMesa(send, cashier, productionId, restockOrder);

    sql(`INSERT INTO productos (id,nombre,unidad,categoria,activo,vendible,tipo)
        VALUES ('qa-insumo-editar','Insumo edición QA','Unidad','QA',true,false,'Insumo');`);
    const originalPurchase = { SucursalId: 'que-taco-1', ProveedorId: 'qa-compra', Tipo: 'Crédito',
        Documento: 'QA-EDIT-ORIGINAL', 'Items[0].ProductoId': 'qa-insumo-editar', 'Items[0].Cantidad': '2',
        'Items[0].PrecioUnitario': '10', __RequestVerificationToken: await token(purchaseUrl, send) };
    const purchaseCreated = await send(purchaseUrl, { form: originalPurchase });
    assert.equal(purchaseCreated.status, 302, await purchaseCreated.text());
    const [purchaseId, accountId, purchaseDate] = sql("SELECT id,cuenta_por_pagar_id,fecha FROM compras WHERE documento='QA-EDIT-ORIGINAL';").split('|');
    const supplierDetail = '/proveedores/qa-compra?sucursalId=que-taco-1';
    const purchaseDetail = '/compras/' + purchaseId;
    const editPurchase = purchaseDetail + '/editar';
    const documents = await (await send(supplierDetail)).text();
    assert.ok(documents.includes(purchaseDetail) && documents.includes(editPurchase));
    assert.match(await (await send(purchaseDetail)).text(), /QA-EDIT-ORIGINAL/);
    const purchaseEditToken = await token(editPurchase, send);
    assert.equal((await send('/bancos/cuentas/nueva', { form: {
        Banco: 'BANCO EDICION QA', Nombre: 'Abonos de prueba', Numero: 'QA-EDICION-COMPRA',
        TipoCuenta: 'Monetaria', SaldoInicial: '20', Activa: 'true', Sucursales: 'que-taco-1',
        __RequestVerificationToken: await token('/bancos', send)
    } })).status, 302);
    const editPaymentBank = sql("SELECT id FROM cuentas_bancarias WHERE numero='QA-EDICION-COMPRA';");
    const paid = await send('/finanzas/cuentas-por-pagar/' + accountId + '/pagar', { form: {
        monto: '8', sucursalId: 'que-taco-1', proveedorId: 'qa-compra', cuentaBancariaId: editPaymentBank,
        __RequestVerificationToken: await token(supplierDetail, send)
    } });
    assert.equal(paid.status, 302);
    assert.equal(sql(`SELECT pagado FROM cuentas_por_pagar WHERE id='${accountId}';`), '8.00');
    const updatePurchase = { Documento: 'QA-EDIT-CORREGIDA', Fecha: purchaseDate,
        'Items[0].ProductoId': 'qa-insumo-editar', 'Items[0].Cantidad': '3', 'Items[0].PrecioUnitario': '12',
        __RequestVerificationToken: purchaseEditToken };
    const invalidPurchaseTotal = await send(editPurchase, { form: { ...updatePurchase, 'Items[0].PrecioUnitario': '1' } });
    assert.equal(invalidPurchaseTotal.status, 200);
    assert.match(await invalidPurchaseTotal.text(), /cubrir los pagos ya registrados/);
    const editedPurchase = await send(editPurchase, { form: updatePurchase });
    assert.equal(editedPurchase.status, 302, await editedPurchase.text());
    assert.equal((await send(editPurchase, { form: updatePurchase })).status, 302);
    assert.equal(sql(`SELECT concat_ws('|',total,pagado,saldo) FROM v_cuentas_por_pagar WHERE id='${accountId}';`), '36.00|8.00|28.00');
    assert.equal(sql(`SELECT count(*) FROM compras WHERE cuenta_por_pagar_id='${accountId}' AND id='${purchaseId}';`), '1');
    assert.equal(sql("SELECT cantidad FROM inventario_existencias WHERE sucursal_id='que-taco-1' AND producto_id='qa-insumo-editar';"), '3.000');
    assert.equal(sql(`SELECT count(*) FROM inventario_movimientos WHERE referencia='${purchaseId}' AND tipo='Ajuste' AND cantidad=1;`), '1');
    assert.equal(sql(`SELECT count(*) FROM bitacora WHERE entidad_id='${purchaseId}' AND accion='Editar';`), '1');
    assert.equal(sql(`SELECT count(*) FROM movimientos_bancarios WHERE cuenta_id='${editPaymentBank}' AND tipo='pago_proveedor' AND monto=8;`), '1');
    console.log('OK edición de compra: proveedor, abonos, cuenta original, delta de stock y bitácora.');

    const photoForm = await send(createProduct, { headers: { 'X-Product-Modal': 'true' } });
    const photoHtml = await photoForm.text();
    assert.equal(photoForm.status, 200);
    assert.match(photoHtml, /type="file"[^>]+name="Foto"|name="Foto"[^>]+type="file"/);
    const photoToken = photoHtml.match(/name="__RequestVerificationToken"[^>]*value="([^"]+)"/)[1];
    const png = new Blob([Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=', 'base64')], { type: 'image/png' });
    async function savePhoto(path, fields, antiforgery) {
        const body = new FormData();
        for (const [key, value] of Object.entries(fields)) body.set(key, value);
        body.set('__RequestVerificationToken', antiforgery);
        if (fields.QuitarFoto !== 'true') body.set('Foto', png, 'producto.png');
        const result = await send(path, { method: 'POST', body, headers: { 'X-Product-Modal': 'true', Accept: 'application/json' } });
        assert.equal(result.status, 200, await result.text());
    }
    const photoProduct = { Nombre: 'Producto fotografía QA', Unidad: 'Unidad', Tipo: 'NoTransformado', PrecioVenta: '10' };
    await savePhoto(createProduct, photoProduct, photoToken);
    const photoId = sql("SELECT id FROM productos WHERE nombre ILIKE 'Producto fotografía QA';");
    assert.match(photoId, /^[\w-]+$/);
    assert.equal((await send('/producto-fotos/' + photoId)).status, 200);
    const editPhoto = '/productos/' + photoId + '/editar';
    await savePhoto(editPhoto, photoProduct, await token(editPhoto, send));
    assert.equal((await send('/producto-fotos/' + photoId)).status, 200);
    await savePhoto(editPhoto, { ...photoProduct, QuitarFoto: 'true' }, await token(editPhoto, send));
    assert.equal(sql(`SELECT count(*) FROM producto_fotos WHERE producto_id='${photoId}';`), '0');
    console.log('OK foto de producto: alta con archivo, reemplazo y eliminación en edición.');

    const menuAdmin = session();
    await ingresar(menuAdmin, 'superadmin-prueba');
    const allProduction = await menuAdmin('/inventario/produccion?sucursalId=all');
    assert.equal(allProduction.status, 200);
    assert.match(await allProduction.text(), /Selecciona una sucursal para crear o completar/);
    const allNewProduction = await menuAdmin('/inventario/produccion?sucursalId=all&nueva=true&recetaId=qa-receta-tortita');
    assert.equal(allNewProduction.status, 200);
    const allNewHtml = await allNewProduction.text();
    assert.match(allNewHtml, /name="recetaId" value="qa-receta-tortita"/);
    assert.doesNotMatch(allNewHtml, /name="OperacionId"/);
    const changeProductionBranch = await menuAdmin('/inventario/produccion?sucursalId=que-taco-1&sucursalTrabajo=que-taco-1&nueva=true&recetaId=qa-receta-tortita');
    assert.equal(changeProductionBranch.status, 302);
    const selectedProductionBranch = await menuAdmin(changeProductionBranch.headers.get('location'));
    assert.equal(selectedProductionBranch.status, 200);
    assert.match(await selectedProductionBranch.text(), /<option value="qa-receta-tortita" selected/);
    await menuAdmin('/inventario/produccion?sucursalTrabajo=all');
    const blockedPlan = await menuAdmin(createProduction, { form: { ...plan, OperacionId: randomUUID(), SucursalId: 'all',
        __RequestVerificationToken: await token(productionPage, menuAdmin) } });
    assert.equal(blockedPlan.status, 400);
    const menu = '/productos/menu-pos';
    const branchOne = 'que-taco-1';
    const branchTwo = 'que-taco-2';
    const branchThree = 'los-esquite';
    const pathForMenu = branch => menu + '?sucursalId=' + branch;
    async function saveMenu(path, branch, form) {
        const response = await menuAdmin(path, { form: { ...form, SucursalId: branch,
            __RequestVerificationToken: await token(pathForMenu(branch), menuAdmin) } });
        assert.equal(response.status, 302, path);
    }
    for (const branch of [branchOne, branchTwo, branchThree]) {
        await saveMenu(menu + '/categorias', branch, { Nombre: 'Postres QA' });
        await saveMenu(menu + '/producto-dotnet', branch, { Categoria: 'Postres QA', Vendible: 'true' });
    }
    const categoryId = sql("SELECT id FROM categorias_menu_sucursal WHERE sucursal_id='que-taco-2' AND nombre='POSTRES QA';");
    assert.match(categoryId, /^[\w-]+$/);
    await saveMenu(menu + '/categorias/' + categoryId + '/editar', branchTwo, { Nombre: 'Especiales QA', Orden: '8' });
    await saveMenu(menu + '/producto-dotnet/precio', branchTwo, { Precio: '17.25' });
    const branchTwoCashier = session();
    await ingresar(branchTwoCashier, 'cajero-dos');
    const secondBranchBefore = (await (await branchTwoCashier('/pos/contexto')).json()).data;
    const localProduct = secondBranchBefore.productos.find(product => product.id === 'producto-dotnet');
    assert.equal(localProduct.precioVenta, 17.25);
    assert.equal(localProduct.categoria, 'ESPECIALES QA');
    await saveMenu(menu + '/producto-dotnet/configuracion', branchTwo, { Orden: '3', Disponible: 'false' });
    const secondBranchPaused = (await (await branchTwoCashier('/pos/contexto')).json()).data;
    assert.ok(!secondBranchPaused.productos.some(product => product.id === 'producto-dotnet'));
    await saveMenu(menu + '/producto-dotnet', branchTwo, { Categoria: 'Especiales QA', Vendible: 'false' });
    assert.equal(sql(`SELECT sucursal_id, categoria, vendible, precio_venta, orden, disponible
        FROM productos_menu_sucursal WHERE producto_id='producto-dotnet' ORDER BY sucursal_id;`),
        ['los-esquite|POSTRES QA|t||0|t', 'que-taco-1|POSTRES QA|t||0|t', 'que-taco-2|ESPECIALES QA|f|17.25|3|f'].join('\n'));
    assert.equal(sql("SELECT precio_venta FROM productos WHERE id='producto-dotnet';"), '10.00');
    for (const branch of [branchOne, branchThree]) {
        const html = await (await menuAdmin(pathForMenu(branch))).text();
        assert.match(html, /POSTRES QA/);
        assert.doesNotMatch(html, /ESPECIALES QA/);
    }
    const firstDrawer = (await (await cashier('/pos/contexto')).json()).data;
    assert.ok(firstDrawer.productos.some(product => product.id === 'producto-dotnet' && product.categoria === 'POSTRES QA'));
    console.log('OK menú POS: categorías, visibilidad, precio, disponibilidad y orden aislados entre las tres sucursales.');

    sql(`INSERT INTO productos (id, nombre, unidad, categoria, activo, precio_venta, vendible, tipo)
        SELECT 'qa-menu-lote-' || n, 'Producto carga menú ' || n, 'Unidad', '', true, 10, true, 'NoTransformado'
        FROM generate_series(1, 180) n;`);
    for (const branch of [branchOne, branchTwo, branchThree]) {
        const pageResponse = await menuAdmin(pathForMenu(branch));
        assert.equal(pageResponse.status, 200);
        const html = await pageResponse.text();
        assert.equal((html.match(/\bdata-product-item\b/g) || []).length, 36);
        assert.equal((html.match(/\bdata-product-row\b/g) || []).length, 0);
        const index = JSON.parse(html.match(/id="mp-catalog-data">([^<]+)<\/script>/)[1]);
        assert.equal(index.filter(product => product.id.startsWith('qa-menu-lote-')).length, 180);
        const fragment = await menuAdmin(menu + '/items?sucursalId=' + branch + '&modo=table&ids=producto-dotnet');
        assert.equal(fragment.status, 200);
        const row = await fragment.text();
        assert.equal((row.match(/\bdata-product-row\b/g) || []).length, 1);
        assert.match(row, /data-product-id="producto-dotnet"/);
    }
    const localPriceResponse = await menuAdmin(menu + '/producto-dotnet/precio', {
        headers: { Accept: 'application/json' },
        form: { Precio: '18.50', SucursalId: branchTwo,
            __RequestVerificationToken: await token(pathForMenu(branchTwo), menuAdmin) }
    });
    assert.equal(localPriceResponse.status, 200);
    const localPriceUpdate = await localPriceResponse.json();
    assert.equal(localPriceUpdate.precioVenta, 18.5);
    assert.equal(localPriceUpdate.precioDeSucursal, true);
    const otherBranch = await send(menu + '/items?sucursalId=' + branchTwo + '&modo=grid&ids=producto-dotnet');
    assert.ok(otherBranch.status === 403 ||
        (otherBranch.status === 302 && /denegado/.test(otherBranch.headers.get('location'))));
    console.log('OK rendimiento menú: 36 tarjetas iniciales, fragmento individual y guardado JSON en tres sucursales.');

    const workSession = session();
    await ingresar(workSession, 'superadmin-prueba');
    const workMenu = await workSession(menu);
    assert.match(await workMenu.text(), /Selecciona una sucursal/);
    const selection = await workSession('/productos/recetas?sucursalTrabajo=que-taco-2');
    assert.equal(selection.status, 302);
    assert.match(selection.headers.get('location'), /sucursalId=que-taco-2/);
    for (const route of [menu, '/gastos', menu]) {
        const workPage = await workSession(route);
        assert.equal(workPage.status, 200);
        assert.match(await workPage.text(), /class="sucursal-selector-name">Que Taco 2</i);
    }
    const scopedPage = await workSession(menu);
    assert.match(await scopedPage.text(), /id="menu-pos-app" data-branch="que-taco-2"/);
    const wrongBranchWrite = await workSession(menu + '/producto-dotnet/precio', {
        form: { Precio: '19.50', SucursalId: branchOne,
            __RequestVerificationToken: await token(menu, workSession) }
    });
    assert.equal(wrongBranchWrite.status, 400);
    assert.equal(sql("SELECT coalesce(precio_venta, 0) FROM productos_menu_sucursal WHERE sucursal_id='que-taco-1' AND producto_id='producto-dotnet';"), '0');
    for (const branch of [branchOne, branchThree]) {
        assert.equal((await workSession(menu + '?sucursalTrabajo=' + branch)).status, 302);
        assert.match(await (await workSession(menu)).text(), new RegExp('id="menu-pos-app" data-branch="' + branch + '"'));
    }
    assert.equal((await workSession(menu + '?sucursalTrabajo=no-existe')).status, 404);
    assert.equal((await workSession(menu + '?sucursalTrabajo=all')).status, 302);
    assert.match(await (await workSession(menu)).text(), /Selecciona una sucursal/);
    console.log('OK sucursal de trabajo: selección persistente, cambio a todas y escritura en otra sucursal bloqueada.');
    const reset = '/usuarios/' + userId + '/contrasena';
    assert.equal((await send(reset, { form: { Password: password, Confirmacion: password,
        __RequestVerificationToken: await token(reset, send) } })).status, 302);
    assert.equal((await send('/usuarios/' + userId + '/desbloquear', {
        form: { __RequestVerificationToken: await token('/usuarios/' + userId, send) }
    })).status, 302);
    assert.equal(sql(`SELECT count(DISTINCT accion) FROM usuario_auditoria
        WHERE usuario_uid='${userId}' AND actor_uid='${username}'
        AND accion IN ('contrasena_restablecida', 'desbloqueado') AND detalle->>'sucursalId'='que-taco-1';`), '2');

    const bankForm = { Banco: 'BANCO QA HTTP', Nombre: 'Cuenta QA HTTP', Numero: 'QA-HTTP-001', TipoCuenta: 'Monetaria',
        SaldoInicial: '12', Activa: 'true', Sucursales: 'que-taco-1' };
    for (let attempt = 0; attempt < 2; attempt++) {
        const response = await send('/bancos/cuentas/nueva', { form: { ...bankForm, __RequestVerificationToken: await token('/bancos', send) } });
        assert.equal(response.status, 302);
    }
    const banks = await send('/bancos');
    assert.equal(banks.status, 200);
    assert.match(await banks.text(), /QA-HTTP-001/);
    assert.equal(sql("SELECT count(*) FROM cuentas_bancarias WHERE numero='QA-HTTP-001';"), '1');
    assert.equal(sql(`SELECT count(*) FROM bitacora a JOIN cuentas_bancarias c ON c.id=a.entidad_id
        WHERE c.numero='QA-HTTP-001' AND a.usuario_uid='${username}' AND a.sucursal_id='que-taco-1'
        AND a.accion='Crear cuenta' AND a.resultado='Exitoso';`), '1');
    const bankId = sql("SELECT id FROM cuentas_bancarias WHERE numero='QA-HTTP-001';");
    assert.match(bankId, /^[\w-]+$/);
    const registered = await send('/bancos/movimientos/nuevo', { form: {
        CuentaId: bankId, Fecha: new Date(Date.now() - 21600000).toISOString().slice(0, 10), Tipo: 'otro_ingreso', Monto: '5',
        Descripcion: 'Movimiento QA', Referencia: 'QA-MOV-001', SucursalId: 'que-taco-1',
        __RequestVerificationToken: await token('/bancos', send)
    } });
    assert.equal(registered.status, 302);
    const movementId = sql(`SELECT id FROM movimientos_bancarios WHERE cuenta_id='${bankId}'
        AND referencia='QA-MOV-001' AND estado='Registrado' AND monto=5;`);
    assert.match(movementId, /^[\w-]+$/);
    for (let attempt = 0; attempt < 2; attempt++) {
        const canceled = await send(`/bancos/movimientos/${movementId}/anular`, { form: {
            motivo: 'Anulación QA', __RequestVerificationToken: await token('/bancos', send)
        } });
        assert.equal(canceled.status, 302);
    }
    assert.equal(sql(`SELECT estado FROM movimientos_bancarios WHERE id='${movementId}';`), 'Anulado');
    assert.equal(sql(`SELECT count(*) FROM bitacora WHERE entidad_id='${movementId}' AND usuario_uid='${username}'
        AND sucursal_id='que-taco-1' AND accion IN ('Registrar movimiento','Anular movimiento') AND resultado='Exitoso';`), '2');
    console.log('OK bitácora HTTP: venta, toma e inicio de conteo, cuenta y movimiento bancario, alta, restablecimiento y desbloqueo de usuario.');

    const bankEvents = sql("SELECT count(*) FROM bitacora WHERE accion='Crear cuenta';");
    sql("ALTER TABLE bitacora ADD CONSTRAINT qa_rechazo_evento CHECK (accion <> 'Crear cuenta') NOT VALID;");
    try {
        const failed = await send('/bancos/cuentas/nueva', { form: { ...bankForm, Numero: 'QA-ROLLBACK',
            __RequestVerificationToken: await token('/bancos', send) } });
        assert.ok(failed.status >= 400 || failed.status === 302);
        await failed.text();
        assert.equal(sql("SELECT count(*) FROM cuentas_bancarias WHERE numero='QA-ROLLBACK';"), '0');
        assert.equal(sql("SELECT count(*) FROM bitacora WHERE accion='Crear cuenta';"), bankEvents);
    } finally {
        sql('ALTER TABLE bitacora DROP CONSTRAINT qa_rechazo_evento;');
    }
    const userEvents = sql("SELECT count(*) FROM usuario_auditoria WHERE accion='creado';");
    sql("ALTER TABLE usuario_auditoria ADD CONSTRAINT qa_rechazo_usuario CHECK (accion <> 'creado') NOT VALID;");
    try {
        const failed = await send(newUser, { form: { ...userForm, Usuario: 'qa-rollback-user',
            __RequestVerificationToken: await token(newUser, send) } });
        assert.equal(failed.status, 200);
        assert.match(await failed.text(), /No se pudo guardar la cuenta/i);
        assert.equal(sql("SELECT count(*) FROM usuarios WHERE lower(username)='qa-rollback-user';"), '0');
        assert.equal(sql("SELECT count(*) FROM usuario_auditoria WHERE accion='creado';"), userEvents);
    } finally {
        sql('ALTER TABLE usuario_auditoria DROP CONSTRAINT qa_rechazo_usuario;');
    }
    console.log('OK caja negra: un fallo al persistir la auditoría revierte la cuenta bancaria y el usuario.');
    return send;
}

async function estres(send) {
    const cashier = session();
    const warehouse = session();
    await ingresar(cashier, 'cajero-prueba');
    await ingresar(warehouse, 'superadmin-prueba');
    const csrf = await token('/pos', cashier);
    const warehouseCsrf = await token('/inventario/traslados?tab=inventario&subtab=existencias', warehouse);
    const catalogSize = massiveLoad ? 1100 : 300;
    const stockInicial = massiveLoad ? 1200 : 500;
    console.log(JSON.stringify({ postgresMaxConnections: Number(sql('SHOW max_connections;')),
        appPoolMax: reserveDbConnections ? 90 : 'predeterminado' }));
    const ventasIniciales = Number(sql("SELECT count(*) FROM pos_ventas;"));
    const pdfIniciales = withRabbit ? Number(sql("SELECT count(*) FROM pos_tickets_pdf WHERE pdf IS NOT NULL;")) : 0;
    sql(`UPDATE inventario_existencias SET cantidad=${stockInicial} WHERE sucursal_id='que-taco-1' AND producto_id='producto-dotnet';`);
    sql(`
        INSERT INTO productos (id, nombre, unidad, categoria, activo, codigo, precio_venta, costo_unitario,
            stock_minimo, vendible, tipo, updated_at)
        SELECT 'qa-carga-' || n, 'Producto carga ' || n, 'Unidad', 'QA', true, 'CARGA-' || n,
            10, 4, 5, true, 'NoTransformado', now() FROM generate_series(1, ${catalogSize}) AS n;
        INSERT INTO inventario_bodega_existencias (producto_id, cantidad, updated_at)
        SELECT id, 20, now() FROM productos WHERE id LIKE 'qa-carga-%';
    `);
    if (distributedStock) sql(`
        INSERT INTO inventario_existencias (sucursal_id, producto_id, cantidad, updated_at)
        SELECT 'que-taco-1', id, 20, now() FROM productos WHERE id LIKE 'qa-carga-%';
    `);
    let ventasEsperadas = 0;
    let ventasIntentadas = 0;
    let entradasIntentadas = 0;
    async function retryConflict(request, code, metric) {
        for (let attempt = 0; ; attempt++) {
            const response = await request();
            if (![409, 429].includes(response.status) || attempt === 12) return response;
            const content = await response.text();
            const data = JSON.parse(content);
            if (data.code !== code) return new Response(content, { status: response.status });
            metric.retries++;
            if (response.status === 429) metric.rateLimited++;
            const retryAfter = Number(response.headers.get('Retry-After') || 0) * 1000;
            await delay(Math.max(retryAfter, Math.min(25 * 2 ** attempt, 400)) + randomInt(25, 125));
        }
    }
    const routes = [
        { path: '/health', run: () => send('/health') },
        { path: '/productos', run: () => send('/productos') },
        { path: '/inventario/traslados?tab=inventario', run: () => warehouse('/inventario/traslados?tab=inventario') },
        { path: '/inventario/traslados/entrada-bodega', run: metric => {
            const product = 'qa-carga-' + (++entradasIntentadas);
            const options = {
                headers: { Accept: 'application/json' },
                form: { OperacionId: randomUUID(), Motivo: 'Entrada de carga QA', 'Items[0].ProductoId': product,
                    'Items[0].Cantidad': '1', __RequestVerificationToken: warehouseCsrf }
            };
            return retryConflict(() => warehouse('/inventario/traslados/entrada-bodega', options), 'REINTENTAR_ENTRADA', metric);
        } },
        { path: '/pos/ventas', run: metric => {
            const product = distributedStock ? 'qa-carga-' + (++ventasIntentadas) : 'producto-dotnet';
            const options = venta(randomUUID(), csrf, product);
            return retryConflict(() => cashier('/pos/ventas', options), 'REINTENTAR_VENTA', metric);
        } }
    ];
    let erroresDefinitivos = 0;
    console.log(JSON.stringify({ escenario: distributedStock ? 'stock distribuido' : 'mismo producto' }));
    const stages = massiveLoad ? [24, 64, 128, 256] : extendedLoad ? [1, 8, 24, 48] : [1, 8, 24];
    const requests = massiveLoad ? 1250 : 120;
    for (const concurrent of stages) {
        const stats = routes.map(() => ({ timings: [], errors: 0, retries: 0, rateLimited: 0 }));
        let next = 0;
        const start = performance.now();
        await Promise.all(Array.from({ length: concurrent }, async () => {
            for (let index = next++; index < requests; index = next++) {
                const time = performance.now();
                const routeIndex = index % routes.length;
                const route = routes[routeIndex];
                const metric = stats[routeIndex];
                try {
                    const response = await route.run(metric);
                    const body = await response.text();
                    if (!response.ok || !body.length) {
                        if (metric.errors === 0) console.error(`Primer fallo: ${route.path} HTTP ${response.status} (${response.status < 500 ? body.slice(0, 160) : 'error del servidor'})`);
                        metric.errors++;
                    }
                    else if (route.path === '/pos/ventas') ventasEsperadas++;
                } catch (error) {
                    if (metric.errors === 0) console.error(`Primer fallo: ${route.path} (${error.message})`);
                    metric.errors++;
                } finally {
                    metric.timings.push(performance.now() - time);
                }
            }
        }));
        const elapsed = (performance.now() - start) / 1000;
        for (const [index, { timings, errors, retries, rateLimited }] of stats.entries()) {
            timings.sort((a, b) => a - b);
            const p95 = timings[Math.ceil(timings.length * .95) - 1];
            const p99 = timings[Math.ceil(timings.length * .99) - 1];
            console.log(JSON.stringify({ ruta: routes[index].path, concurrentes: concurrent, solicitudes: timings.length,
                errores: errors, reintentos: retries, limitadas429: rateLimited, p95Ms: Math.round(p95),
                p99Ms: Math.round(p99), porSegundo: Math.round(timings.length / elapsed) }));
        }
        erroresDefinitivos += stats.reduce((total, item) => total + item.errors, 0);
    }
    assert.equal(Number(sql("SELECT count(*) FROM pos_ventas;")) - ventasIniciales, ventasEsperadas);
    const unidadesVendidas = distributedStock
        ? Number(sql("SELECT count(*) FROM inventario_existencias WHERE sucursal_id='que-taco-1' AND producto_id LIKE 'qa-carga-%' AND cantidad=19;"))
        : stockInicial - Number(sql("SELECT cantidad FROM inventario_existencias WHERE sucursal_id='que-taco-1' AND producto_id='producto-dotnet';"));
    assert.equal(unidadesVendidas, ventasEsperadas, 'El inventario de sucursal debe reflejar una unidad por venta');
    assert.equal(Number(sql("SELECT count(*) FROM inventario_bodega_existencias WHERE producto_id LIKE 'qa-carga-%' AND cantidad=21;")),
        entradasIntentadas, 'No persistieron todas las entradas de bodega');
    assert.equal(Number(sql(`SELECT count(*) FROM inventario_bodega_movimientos m
        JOIN bitacora a ON a.entidad_id=m.operacion_id AND a.usuario_uid=m.actor_uid
        WHERE m.producto_id LIKE 'qa-carga-%' AND m.tipo='EntradaDirecta' AND m.cantidad=1
        AND a.accion='Entrada directa a bodega' AND a.resultado='Exitoso';`)), entradasIntentadas,
        'Las entradas de bodega deben tener un solo movimiento con su evento');
    assert.equal(erroresDefinitivos, 0, 'Hay solicitudes fallidas bajo carga');
    if (withRabbit) {
        await waitFor(() => Number(sql("SELECT count(*) FROM pos_tickets_pdf WHERE pdf IS NOT NULL;"))
            === pdfIniciales + ventasEsperadas, 'Quedaron PDFs pendientes después de la carga', massiveLoad ? 240 : 40);
        assert.equal(Number(sql("SELECT count(*) FROM pos_tickets_pdf WHERE pdf IS NULL;")), 0);
        console.log(`OK RabbitMQ bajo carga: ${ventasEsperadas} PDFs generados y cero pendientes.`);
    }
    console.log(JSON.stringify({ ventasPersistidas: ventasEsperadas, entradasPersistidas: entradasIntentadas,
        conexionesPostgresAlCerrar: Number(sql('SELECT count(*) FROM pg_stat_activity WHERE backend_type = \'client backend\';')) }));
}

(async () => {
    try {
        if (ownsImage) {
            console.log('Construyendo la imagen del checkout actual…');
            docker(['build', '-f', 'backend-dotnet/Dockerfile', '-t', image, '.']);
        }
        docker(['network', 'create', app]);
        if (withRabbit) {
            docker(['run', '-d', '--name', rabbit, '--hostname', rabbit, '--network', app, '--network-alias', 'tickets-broker',
                '-e', 'RABBITMQ_DEFAULT_USER=qa', '-e', 'RABBITMQ_DEFAULT_PASS=' + rabbitPassword, 'rabbitmq:4.2-alpine']);
            await waitFor(() => docker(['exec', '--user', 'rabbitmq', rabbit, 'sh', '-ec',
                'test -s /var/lib/rabbitmq/.erlang.cookie && rabbitmq-diagnostics -q check_port_connectivity && echo QA_RABBIT_READY'], null, true)
                ?.includes('QA_RABBIT_READY'), 'RabbitMQ temporal no inició');
        }
        docker(['run', '-d', '--name', db, '--network', app,
            '-e', 'POSTGRES_USER=qa', '-e', 'POSTGRES_PASSWORD=local-http-qa', '-e', 'POSTGRES_DB=' + database,
            '--mount', 'type=bind,source=' + root + ',target=/qa,readonly', 'postgres:16-alpine']);
        await waitFor(() => docker(['exec', db, 'pg_isready', '-h', '127.0.0.1', '-U', 'qa', '-d', database], null, true)?.includes('accepting connections'),
            'PostgreSQL temporal no inició');
        docker(['exec', db, 'sh', '-ec', 'export PGDATABASE="$POSTGRES_DB"; export PGOPTIONS="-c client_min_messages=error"; psql -qX -v ON_ERROR_STOP=1 -U qa -f /qa/backend/db/schema.sql; for f in /qa/backend/db/migrations/*.sql; do psql -qX -v ON_ERROR_STOP=1 -U qa -f "$f"; done; psql -qX -v ON_ERROR_STOP=1 -U qa -f /qa/backend-dotnet/ControlOperativo.Checks/fixtures/pos-fixture.sql']);
        docker(['exec', '-i', db, 'psql', '-qX', '-v', 'ON_ERROR_STOP=1', '-U', 'qa', '-d', database], `
            INSERT INTO usuarios(uid, username, email, email_lower, role, sucursal_id, password_hash, disabled, must_change_password)
            VALUES ('${username}', '${username}', '${username}@example.invalid', '${username}@example.invalid', 'admin', 'que-taco-1', '${hash}', false, false);
            UPDATE usuarios SET password_hash='${hash}', must_change_password=false
                WHERE uid IN ('cajero-prueba','superadmin-prueba','cajero-controles','cajero-dos');
        `);
        docker(['run', '-d', '--name', app, '--network', app, '-p', '127.0.0.1::8080',
            '-e', 'ASPNETCORE_ENVIRONMENT=Development', '-e', 'Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command=Warning',
            ...(withRabbit ? ['-e', 'TicketsPdf__RabbitHost=tickets-broker', '-e', 'TicketsPdf__RabbitUser=qa', '-e', 'TicketsPdf__RabbitPassword=' + rabbitPassword] : []),
            '-e', 'ConnectionStrings__Postgres=Host=' + db + ';Database=' + database + ';Username=qa;Password=local-http-qa'
                + (reserveDbConnections ? ';Maximum Pool Size=90' : ''), image]);
        origin = 'http://' + docker(['port', app, '8080/tcp']);
        await waitFor(async () => {
            try { return (await fetch(origin + '/health', { signal: AbortSignal.timeout(1500) })).ok; } catch { return false; }
        }, 'La aplicación temporal no quedó lista');
        if (onlyLoad) {
            const admin = session();
            await ingresar(admin, username);
            await estres(admin);
        } else {
            const admin = await cajaNegra();
            if (!onlySmoke) await estres(admin);
        }
    } catch (error) {
        console.error(docker(['logs', '--tail', '30', app], null, true));
        if (withRabbit) console.error(docker(['logs', '--tail', '20', rabbit], null, true));
        throw error;
    } finally {
        docker(['rm', '-f', '-v', app, db], null, true);
        if (withRabbit) docker(['rm', '-f', '-v', rabbit], null, true);
        docker(['network', 'rm', app], null, true);
        if (ownsImage) docker(['image', 'rm', image], null, true);
    }
})().catch(error => { console.error(error.message); process.exitCode = 1; });
