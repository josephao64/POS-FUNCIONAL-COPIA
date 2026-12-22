BEGIN;

CREATE TABLE producto_complementos (
    producto_id text NOT NULL REFERENCES productos(id) ON DELETE CASCADE,
    complemento_id text NOT NULL REFERENCES productos(id) ON DELETE CASCADE,
    PRIMARY KEY (producto_id, complemento_id),
    CHECK (producto_id <> complemento_id)
);

ALTER TABLE pos_venta_items
    ADD COLUMN complemento_id text,
    ADD COLUMN complemento_nombre text,
    ADD CONSTRAINT pos_venta_items_complemento_completo
        CHECK ((complemento_id IS NULL) = (complemento_nombre IS NULL));

COMMIT;
