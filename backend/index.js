// backend/index.js
require('dotenv').config();
const fs = require('fs');
const path = require('path');
const express = require('express');
const cors = require('cors');
const http = require('http');
const { pool } = require('./db/pool');

const app = express();

/* ========= Config ========= */
const PORT = process.env.PORT || 3001;

if ((process.env.JWT_SECRET || '').length < 32) {
  console.error('❌ JWT_SECRET requerido (mínimo 32 caracteres). Revisa backend/.env');
  process.exit(1);
}

// Orígenes permitidos
function parseAllowedOrigins() {
  const raw =
    process.env.ALLOWED_ORIGINS ||
    process.env.ALLOWED_ORIGIN ||
    'http://localhost:3000';
  return raw.split(',').map(s => s.trim()).filter(Boolean);
}
const allowedOrigins = parseAllowedOrigins();

// CORS
const corsOptions = {
  origin: (origin, cb) => {
    if (!origin) return cb(null, true);
    if (allowedOrigins.includes(origin)) return cb(null, true);
    return cb(new Error(`Origen no permitido: ${origin}`));
  },
  methods: ['GET', 'POST', 'PUT', 'PATCH', 'DELETE', 'OPTIONS'],
  allowedHeaders: ['Content-Type', 'Authorization', 'X-Sucursal-Activa'],
  credentials: false,
  maxAge: 86400,
};

app.set('trust proxy', true);
app.use(cors(corsOptions));
// Comprobantes viajan en base64 dentro del JSON (máx. 10 MB de archivo ≈ 13.4 MB en base64)
app.use(express.json({ limit: '15mb' }));
app.options('*', cors(corsOptions));

// Bitácora general: registra toda petición que cambia datos (después de responder, sin bloquearla).
app.use(require('./lib/bitacora').middleware);

/* ========= Rutas ========= */
app.use('/api/auth', require('./routes/session'));
app.use('/api/admin', require('./routes/admin'));
app.use('/api/bitacora', require('./routes/bitacora'));
app.use('/api/data', require('./routes/data'));
app.use('/api/finanzas', require('./routes/finanzas'));
app.use('/api/proveedores', require('./routes/proveedores'));
app.use('/api/liquidaciones', require('./routes/liquidaciones').router);
app.use('/api/reportes', require('./routes/reportes'));
app.use('/api/resultados', require('./routes/resultados'));
app.use('/api/pagos-administrativos', require('./routes/pagos-administrativos'));
app.use('/api/bancos', require('./routes/bancos'));
app.use('/api/productos', require('./routes/productos').router);
app.use('/api/pos', require('./routes/pos'));
app.use('/api/recetas', require('./routes/recetas'));
app.use('/api/tipos-gasto', require('./routes/tipos-gasto').router);
app.use('/api/beneficiarios-gasto', require('./routes/beneficiarios-gasto').router);

/* ========= Healthcheck ========= */
app.get('/api/health', async (_req, res) => {
  try {
    const { rows } = await pool.query('SELECT count(*)::int AS usuarios, now() AS db_time FROM usuarios');
    res.json({
      ok: true,
      database: 'postgresql',
      usuarios: rows[0].usuarios,
      dbTime: rows[0].db_time,
      allowedOrigins,
    });
  } catch (err) {
    res.status(500).json({ ok: false, error: err.message });
  }
});

/* ========= Frontend (build de React) =========
   En la imagen Docker, el build vive en ./public. Las rutas que no son /api
   devuelven index.html para que React Router resuelva /Finanzas, /login, etc. */
const PUBLIC_DIR = path.join(__dirname, 'public');
if (fs.existsSync(path.join(PUBLIC_DIR, 'index.html'))) {
  app.use(express.static(PUBLIC_DIR, { index: false, maxAge: '1h' }));
  app.get(/^\/(?!api\/).*/, (_req, res) => {
    res.sendFile(path.join(PUBLIC_DIR, 'index.html'));
  });
}

/* ========= 404 y errores ========= */
app.use((_req, res) => {
  res.status(404).json({ ok: false, message: 'Ruta no encontrada' });
});

// Nunca se registra ni se devuelve el cuerpo de la petición (puede traer contraseñas).
app.use((err, req, res, _next) => {
  // El mensaje de JSON.parse incluye un fragmento del cuerpo recibido: no se registra ni se devuelve.
  if (err && (err.type === 'entity.parse.failed' || err.type === 'entity.too.large')) {
    console.error(`❌ Petición rechazada (${err.type}): ${req.method} ${req.path}`);
    return res.status(err.status || 400).json({
      ok: false,
      message: err.type === 'entity.too.large' ? 'La solicitud es demasiado grande.' : 'La solicitud no tiene un formato válido.',
    });
  }
  const status = Number(err?.status || err?.statusCode) || 500;
  console.error(`❌ Error en ${req.method} ${req.path}:`, err && err.stack ? err.stack : err);
  res.status(status).json({
    ok: false,
    // Los errores de negocio (4xx) traen un mensaje pensado para el usuario; los internos no se exponen.
    message: status < 500 && err?.message ? err.message : 'Error interno del servidor',
  });
});

/* ========= Server ========= */
const server = http.createServer({ maxHeaderSize: 65536 }, app);
server.listen(PORT, () => {
  console.log(`✅ Servidor corriendo en http://localhost:${PORT}`);
  console.log(`🌐 Orígenes permitidos: ${allowedOrigins.join(', ')}`);
  // Comprobantes: se conservan 30 días y luego se elimina el archivo (los datos del movimiento quedan).
  require('./lib/retencion').programarRetencion();
  require('./lib/bitacora').programarLimpiezaBitacora();
});
