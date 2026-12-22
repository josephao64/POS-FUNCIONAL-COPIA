import React from 'react';

const MoneyField = ({ label, value, onChange, disabled, required = false }) => (
  <label className="efectivo-field">
    <span>{label}</span>
    <span className="efectivo-input-wrap">
      <span>Q</span>
      <input
        type="text"
        inputMode="decimal"
        value={value ?? ''}
        placeholder="0.00"
        required={required}
        disabled={disabled}
        onChange={e => {
          const next = e.target.value.replace(',', '.');
          if (/^\d*(?:\.\d{0,2})?$/.test(next)) onChange(next);
        }}
      />
    </span>
  </label>
);

export default function EfectivoGrid({ arqueo = [], setArq, readOnly = false }) {
  return (
    <section className="efectivo-panel">
      <h3>Registro de efectivo</h3>
      <p>Ingresa el total de dinero contado para este cierre.</p>
      <MoneyField
        label="Total de dinero / efectivo"
        value={arqueo[0]?.efectivoManual}
        onChange={value => setArq(0, 'efectivoManual', value)}
        disabled={readOnly}
        required
      />
    </section>
  );
}
