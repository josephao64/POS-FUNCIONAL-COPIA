(() => {
    function syncSelector(control) {
        const form = control.form;
        if (!form || form.method.toLowerCase() !== 'get' || !control.value) return;
        let marker = form.elements.namedItem('sucursalTrabajo');
        if (!marker) {
            marker = document.createElement('input');
            marker.type = 'hidden';
            marker.name = 'sucursalTrabajo';
            form.append(marker);
        }
        marker.value = control.value;
    }

    document.addEventListener('change', event => {
        const control = event.target;
        if (control.matches('select[name="sucursalId" i]')) syncSelector(control);
    }, true);
    document.addEventListener('submit', event => {
        const form = event.target;
        const control = form.querySelector('select[name="sucursalId" i]');
        if (control) syncSelector(control);
    }, true);
})();
