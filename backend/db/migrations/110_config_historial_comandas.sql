BEGIN;
CREATE TABLE IF NOT EXISTS comanda_historial_config (
  sucursal_id text PRIMARY KEY REFERENCES sucursales(id) ON DELETE RESTRICT,
  periodo text NOT NULL DEFAULT 'Dia' CHECK (periodo IN ('Dia','Horas')),
  horas integer NOT NULL DEFAULT 24 CHECK (horas BETWEEN 1 AND 8760),
  conservacion_dias integer CHECK (conservacion_dias BETWEEN 1 AND 36500),
  actualizado_por text REFERENCES usuarios(uid) ON DELETE RESTRICT,
  actualizado_at timestamptz NOT NULL DEFAULT now()
);
COMMIT;
