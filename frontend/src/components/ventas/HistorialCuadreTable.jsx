import React from 'react';
import { totalEfectivoCaja, toMoney } from '../../utils/numbers';
import { formatDate } from '../../utils/dates';

const hora = value => value ? new Date(value).toLocaleString('es-GT', { dateStyle: 'short', timeStyle: 'short' }) : '—';

export default function HistorialCuadreTable({ cuadres = [], sucursalesMap = {}, turnosMap = {}, onVer, onEditar, onDescargar, onEliminar, canManage = false, canDownload = false }) {
  const headers = ['Fecha', 'Sucursal', 'Turno', 'Usuario', 'Estado', 'Inicio', 'Cierre', 'Efectivo', 'Acciones'];
  return <div className="ventas-tabla-wrap"><table className="ventas-tabla">
    <thead><tr>{headers.map(h => <th key={h}>{h}</th>)}</tr></thead>
    <tbody>{cuadres.map(c => {
      const usuario = c.username || c.createdBy?.username || '—';
      const turno = c.turnoId ? (turnosMap[c.turnoId] || c.turnoId) : 'Sin turno / Histórico';
      const ef = totalEfectivoCaja(Array.isArray(c.arqueo) ? c.arqueo[0] : {});
      const values = [formatDate(c.fecha), sucursalesMap[c.sucursalId] || '—', turno, usuario, c.estado || 'Histórico', hora(c.inicioAt), hora(c.cierreAt), toMoney(ef)];
      return <tr key={c.id}>
        {values.map((v, i) => <td key={headers[i]} data-label={headers[i]}>{v}</td>)}
        <td data-label="Acciones"><div className="acciones">
          <button className="btn-min" onClick={() => onVer?.(c)}>Ver</button>
          {canManage && <button className="btn-min" onClick={() => onEditar?.(c)}>Editar</button>}
          {canDownload && <button className="btn-min" onClick={() => onDescargar?.(c)}>Descargar</button>}
          {canManage && !c.aperturaId && <button className="btn-min danger" onClick={() => onEliminar?.(c.id)}>Eliminar</button>}
        </div></td>
      </tr>;
    })}</tbody>
  </table></div>;
}
