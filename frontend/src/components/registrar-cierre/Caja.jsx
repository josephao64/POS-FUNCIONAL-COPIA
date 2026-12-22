import React, { useCallback, useEffect, useState } from 'react';
import { listAperturasActivas } from '../../services/data';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import AperturaTurno from './AperturaTurno';
import CuadreTurno from './CuadreTurno';

export default function Caja() {
  const { me, todas } = useSucursalActiva();
  const [estado, setEstado] = useState({ cargando: true, abierta: false, error: '' });

  const consultar = useCallback(() => {
    let vivo = true;
    setEstado((s) => ({ ...s, cargando: true }));
    listAperturasActivas()
      .then((a) => { if (vivo) setEstado({ cargando: false, abierta: a.length > 0, error: '' }); })
      .catch((e) => { if (vivo) setEstado({ cargando: false, abierta: false, error: e.message || 'No se pudo consultar la caja' }); });
    return () => { vivo = false; };
  }, []);

  useEffect(() => {
    let vivo = true;
    listAperturasActivas()
      .then((a) => { if (vivo) setEstado({ cargando: false, abierta: a.length > 0, error: '' }); })
      .catch((e) => { if (vivo) setEstado({ cargando: false, abierta: false, error: e.message || 'No se pudo consultar la caja' }); });
    return () => { vivo = false; };
  }, []);

  if (me.role === 'superadmin' && todas) return <div className="ct-shell"><h1>Panel de caja</h1><p>Selecciona una sucursal en la barra lateral para abrir su caja.</p></div>;
  if (estado.cargando) return <div className="ct-shell">Cargando caja…</div>;
  if (estado.error) return <div className="ct-shell" role="alert">{estado.error}</div>;
  return estado.abierta
    ? <CuadreTurno onCerrado={consultar} />
    : <AperturaTurno onAbierto={consultar} />;
}
