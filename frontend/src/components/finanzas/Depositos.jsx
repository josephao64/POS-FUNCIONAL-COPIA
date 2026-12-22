import React from 'react';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import DepositosModal from './DepositosModal';

// Depósitos (administrador): pendiente de depositar, registrar depósito e historial del periodo.
// Reutiliza el mismo resumen del modal, mostrado como página.
export default function Depositos() {
  const { sucursalId } = useSucursalActiva();
  if (!sucursalId) return null;
  return <DepositosModal key={sucursalId} sucursalId={sucursalId} isAdmin inline />;
}
