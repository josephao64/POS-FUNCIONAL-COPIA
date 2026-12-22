CREATE TABLE IF NOT EXISTS clientes_nit (
    nit VARCHAR(32) PRIMARY KEY,
    nombre VARCHAR(160) NOT NULL,
    actualizado_at TIMESTAMPTZ NOT NULL DEFAULT now()
);

INSERT INTO clientes_nit (nit, nombre, actualizado_at)
SELECT DISTINCT ON (upper(trim(nit))) upper(trim(nit)), trim(cliente), created_at
FROM pos_ventas
WHERE nit IS NOT NULL AND upper(trim(nit)) <> 'CF'
  AND length(trim(nit)) BETWEEN 2 AND 32
  AND cliente IS NOT NULL AND trim(cliente) <> ''
ORDER BY upper(trim(nit)), created_at DESC
ON CONFLICT (nit) DO NOTHING;
