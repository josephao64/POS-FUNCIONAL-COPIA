CREATE TABLE IF NOT EXISTS categorias_ocultas_pos (
    sucursal_id text NOT NULL REFERENCES sucursales(id) ON DELETE CASCADE,
    categoria_id text NOT NULL REFERENCES categorias_productos(id) ON DELETE CASCADE,
    PRIMARY KEY (sucursal_id, categoria_id)
);
