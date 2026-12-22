CREATE TABLE IF NOT EXISTS pos_tickets_pdf (
    venta_id TEXT PRIMARY KEY REFERENCES pos_ventas(id),
    siguiente_intento TIMESTAMPTZ NOT NULL DEFAULT now(),
    pdf BYTEA
);

CREATE INDEX IF NOT EXISTS pos_tickets_pdf_pendientes
    ON pos_tickets_pdf (siguiente_intento, venta_id) WHERE pdf IS NULL;
