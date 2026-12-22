(() => {
  const rows = document.getElementById('instruction-rows');
  const add = document.getElementById('instruction-add');
  const template = document.getElementById('instruction-template');
  if (!rows || !add || !template) return;

  function update(row) {
    const type = row.querySelector('.instruction-type').value;
    row.querySelectorAll('.instruction-bank').forEach((field) => { field.hidden = type !== 'depositar'; });
    row.querySelectorAll('.instruction-provider').forEach((field) => { field.hidden = type !== 'proveedor'; });
    row.querySelectorAll('.instruction-service').forEach((field) => { field.hidden = type !== 'servicio'; });
    const provider = row.querySelector('.instruction-provider-select').value;
    row.querySelectorAll('.instruction-payable-select option[data-provider], .instruction-vendor-account option[data-provider]')
      .forEach((option) => { option.hidden = option.dataset.provider !== provider; });
  }

  // MVC binds contiguous indexes. Reindex after a removal before the form is sent.
  function reindex() {
    rows.querySelectorAll('.instruction-row').forEach((row, index) => {
      row.querySelectorAll('[name]').forEach((input) => {
        input.name = input.name.replace(/^Instrucciones\[(?:\d+|__i__)\]/, `Instrucciones[${index}]`);
      });
    });
  }

  rows.addEventListener('change', (event) => {
    if (event.target.matches('.instruction-type, .instruction-provider-select')) {
      update(event.target.closest('.instruction-row'));
    }
  });
  rows.addEventListener('click', (event) => {
    const button = event.target.closest('.instruction-remove');
    if (!button) return;
    button.closest('.instruction-row').remove();
    reindex();
  });
  rows.querySelectorAll('.instruction-row').forEach(update);

  add.addEventListener('click', () => {
    const fragment = template.content.cloneNode(true);
    const row = fragment.querySelector('.instruction-row');
    rows.append(fragment);
    reindex();
    update(row);
    row.querySelector('.instruction-type').focus();
  });
})();
