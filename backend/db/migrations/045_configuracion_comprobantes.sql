CREATE TABLE IF NOT EXISTS comprobante_reglas (
  sucursal_id text NOT NULL REFERENCES sucursales(id),
  metodo text NOT NULL,
  activa boolean NOT NULL DEFAULT false,
  modalidad text NOT NULL DEFAULT 'Ticket' CHECK (modalidad IN ('Ticket','FEL','Mixto','Manual')),
  patron text NOT NULL DEFAULT 'Ticket',
  contador bigint NOT NULL DEFAULT 0,
  impresion_automatica boolean NOT NULL DEFAULT false,
  dias_semana text NOT NULL DEFAULT '',
  hora_inicio time,
  hora_fin time,
  prioridad integer NOT NULL DEFAULT 0,
  updated_at timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (sucursal_id,metodo)
);
ALTER TABLE pos_ventas ADD COLUMN IF NOT EXISTS tipo_tarjeta text NOT NULL DEFAULT '';
CREATE TABLE IF NOT EXISTS comprobante_ventas (
  venta_id text PRIMARY KEY REFERENCES pos_ventas(id),
  sucursal_id text NOT NULL REFERENCES sucursales(id),
  metodo text NOT NULL,
  tipo text NOT NULL CHECK (tipo IN ('Ticket','FEL')),
  regla text NOT NULL,
  estado text NOT NULL CHECK (estado IN ('Interno','PendienteFEL')),
  impresion_automatica boolean NOT NULL DEFAULT false,
  created_at timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS infile_configuracion (
  sucursal_id text PRIMARY KEY REFERENCES sucursales(id),
  nit text NOT NULL DEFAULT '',
  razon_social text NOT NULL DEFAULT '',
  nombre_comercial text NOT NULL DEFAULT '',
  direccion text NOT NULL DEFAULT '',
  establecimiento text NOT NULL DEFAULT '',
  regimen text NOT NULL DEFAULT '',
  usuario text NOT NULL DEFAULT '',
  llave_firma_cifrada text NOT NULL DEFAULT '',
  llave_certificacion_cifrada text NOT NULL DEFAULT '',
  credenciales_adicionales_cifradas text NOT NULL DEFAULT '',
  url_pruebas text NOT NULL DEFAULT '',
  url_produccion text NOT NULL DEFAULT '',
  ambiente text NOT NULL DEFAULT 'Pruebas' CHECK (ambiente IN ('Pruebas','Produccion')),
  activa boolean NOT NULL DEFAULT false,
  updated_at timestamptz NOT NULL DEFAULT now()
);
