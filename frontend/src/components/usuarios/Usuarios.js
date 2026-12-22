import React, { useCallback, useEffect, useMemo, useState } from 'react';
import Swal from 'sweetalert2';
import { useMe } from '../../hooks/useMe';
import { useSucursalActiva } from '../../context/SucursalActivaContext';
import { listUsuarios, createUsuario, updateUsuario, desbloquearUsuario, listSucursales, getUsuarioAuditoria } from '../../services/data';
import './Usuarios.css';
import SucursalSelector from '../nav-bar/SucursalSelector';
import AccionesMenu from './AccionesMenu';

const MIN_PASSWORD = 10;
const blank = { username: '', password: '', role: 'viewer', sucursalId: '', disabled: false, mustChangePassword: true };
const dateText = value => value ? new Date(value).toLocaleString('es-GT') : '—';
const roleText = role => role === 'superadmin' ? 'Superadministrador' : role === 'admin' ? 'Administrador' : 'Cajero';
const ACCIONES = { creado:'Usuario creado', contrasena_restablecida:'Restablecimiento de contraseña', contrasena_cambiada:'Cambio de contraseña por el usuario',
  bloqueado_por_intentos:'Bloqueo por intentos fallidos', desbloqueado:'Desbloqueo', usuario_modificado:'Usuario modificado',
  rol_cambiado:'Rol cambiado', sucursal_cambiada:'Sucursal cambiada', deshabilitado:'Deshabilitado', habilitado:'Habilitado' };
const accionText = a => ACCIONES[a] || String(a).replaceAll('_',' ');
const horaText = value => new Date(value).toLocaleTimeString('es-GT', { hour:'2-digit', minute:'2-digit' });

export default function Usuarios() {
  const me = useMe();
  // Con una sucursal actual: solo sus cajeros; los administradores (globales) se gestionan desde "Todas las sucursales".
  const { sucursalId: sucActual, todas, nombreSucursal } = useSucursalActiva();
  const [usuarios, setUsuarios] = useState([]);
  const [sucursales, setSucursales] = useState([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [status, setStatus] = useState('active');
  const [query, setQuery] = useState('');
  const [rol, setRol] = useState('');
  const [menuId, setMenuId] = useState('');
  const cerrarMenu = useCallback(() => setMenuId(''), []);
  const [modal, setModal] = useState('');
  const [selected, setSelected] = useState(null);
  const [form, setForm] = useState(blank);
  const [password, setPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [mustChange, setMustChange] = useState(true);
  const [showPassword, setShowPassword] = useState(false);
  const [busy, setBusy] = useState(false);
  const [audit, setAudit] = useState([]);

  const sucMap = useMemo(() => Object.fromEntries(sucursales.map(s => [s.id, s.nombre])), [sucursales]);
  const refresh = async () => setUsuarios(await listUsuarios());
  useEffect(() => { let mounted = true; Promise.all([listUsuarios(), listSucursales()]).then(([u,s]) => {
    if (mounted) { setUsuarios(u); setSucursales(s); }
  }).catch(e => { if (mounted) setError(e.message || 'No se pudo cargar Usuarios'); }).finally(() => { if (mounted) setLoading(false); });
    return () => { mounted = false; };
  }, [sucActual]);

  const filtered = useMemo(() => usuarios.filter(u => {
    if (status === 'active' && u.disabled) return false;
    if (status === 'disabled' && !u.disabled) return false;
    if (rol && u.role !== rol) return false;
    const haystack = [u.username,roleText(u.role),u.role,sucMap[u.sucursalId],u.role === 'superadmin' ? 'Todas las sucursales' : ''].join(' ').toLowerCase();
    return haystack.includes(query.trim().toLowerCase());
  }), [usuarios,status,query,rol,sucMap]);

  const open = (type, user = null) => {
    setMenuId(''); setSelected(user); setModal(type); setShowPassword(false); setPassword(''); setConfirmPassword(''); setMustChange(true); setAudit([]);
    setForm(user ? { username:user.username||'', password:'', role:user.role||'viewer', sucursalId:user.sucursalId||'', disabled:Boolean(user.disabled) } : {...blank, sucursalId: todas ? '' : sucActual});
    if (user && type === 'detail') getUsuarioAuditoria(user.uid).then(setAudit).catch(() => setAudit([]));
  };
  const close = () => { if (!busy) setModal(''); };
  const field = (key, value) => setForm(prev => ({ ...prev, [key]:value }));

  const save = async e => {
    e.preventDefault();
    if (!form.username.trim()) return Swal.fire('Usuario', 'Ingresa el nombre de usuario.', 'warning');
    if (form.role !== 'superadmin' && !form.sucursalId) return Swal.fire('Sucursal', 'Selecciona una sucursal para el administrador o cajero.', 'warning');
    if (modal === 'create' && form.password.length < MIN_PASSWORD) return Swal.fire('Contraseña', `Usa al menos ${MIN_PASSWORD} caracteres.`, 'warning');
    setBusy(true);
    try {
      const payload = { username:form.username.trim(), role:form.role,
        sucursalId:form.role !== 'superadmin' ? form.sucursalId : null, disabled:form.disabled };
      if (modal === 'create') await createUsuario({...payload,password:form.password,mustChangePassword:form.mustChangePassword});
      else await updateUsuario({...payload,uid:selected.uid});
      await refresh(); setModal('');
      Swal.fire('Guardado', modal === 'create' ? 'Usuario creado.' : 'Usuario actualizado.', 'success');
    } catch (err) { Swal.fire('Error', err.message || 'No se pudo guardar.', 'error'); }
    finally { setBusy(false); }
  };
  const resetPassword = async e => {
    e.preventDefault();
    if (password.length < MIN_PASSWORD) return Swal.fire('Contraseña', `Usa al menos ${MIN_PASSWORD} caracteres.`, 'warning');
    if (password !== confirmPassword) return Swal.fire('Contraseña', 'Las contraseñas no coinciden.', 'warning');
    setBusy(true);
    try { await updateUsuario({uid:selected.uid,password,mustChangePassword:mustChange}); await refresh(); setModal(''); Swal.fire('Actualizada', 'La contraseña fue restablecida y sus sesiones abiertas se cerraron.', 'success'); }
    catch (err) { Swal.fire('Error', err.message || 'No se pudo actualizar.', 'error'); }
    finally { setBusy(false); }
  };
  const desbloquear = async user => {
    setBusy(true);
    try { await desbloquearUsuario(user.uid); await refresh(); setMenuId(''); Swal.fire('Desbloqueado', `${user.username} ya puede intentar iniciar sesión.`, 'success'); }
    catch (err) { Swal.fire('Error', err.message || 'No se pudo desbloquear.', 'error'); }
    finally { setBusy(false); }
  };
  const toggle = async user => {
    if (user.uid === me.uid && !user.disabled) return Swal.fire('No permitido', 'No puedes deshabilitar tu propia cuenta.', 'info');
    const action = user.disabled ? 'habilitar' : 'deshabilitar';
    const result = await Swal.fire({title:`¿Desea ${action} a ${user.username}?`,
      text:user.disabled ? 'El usuario podrá iniciar sesión nuevamente.' : 'No podrá iniciar sesión; su historial permanecerá disponible.',
      icon:'warning',showCancelButton:true,confirmButtonText:user.disabled?'Habilitar':'Deshabilitar',cancelButtonText:'Cancelar'});
    if (!result.isConfirmed) return;
    setBusy(true);
    try { await updateUsuario({uid:user.uid,disabled:!user.disabled}); await refresh(); setMenuId(''); Swal.fire('Actualizado', `Usuario ${user.disabled?'habilitado':'deshabilitado'}.`, 'success'); }
    catch (err) { Swal.fire('Error', err.message || 'No se pudo cambiar el estado.', 'error'); }
    finally { setBusy(false); }
  };

  return <main className="usuarios-shell">
    <header className="usuarios-header"><div><h1>Usuarios</h1>{!todas && <p className="usuarios-contexto">Usuarios de {nombreSucursal}</p>}</div><button className="usuarios-primary" onClick={() => open('create')}>+ Crear nuevo usuario</button></header>
    <section className="usuarios-card">
      <div className="usuarios-toolbar"><input aria-label="Buscar usuario" placeholder="Buscar usuario, rol o sucursal" value={query} onChange={e => setQuery(e.target.value)} />
        <select aria-label="Estado" value={status} onChange={e => setStatus(e.target.value)}><option value="active">Activos</option><option value="disabled">Deshabilitados</option><option value="all">Todos</option></select>
        <select aria-label="Rol" value={rol} onChange={e => setRol(e.target.value)}><option value="">Todos los roles</option>{[...new Set(usuarios.map(u => u.role))].map(r => <option key={r} value={r}>{roleText(r)}</option>)}</select></div>
      {error && <p role="alert">{error}</p>}
      <div className="usuarios-table-wrap"><table className="usuarios-table"><thead><tr><th>Usuario</th><th>Rol</th><th>Sucursal</th><th>Estado</th><th>Actualizado</th><th>Acciones</th></tr></thead><tbody>
        {loading ? <tr><td colSpan="6">Cargando…</td></tr> : filtered.length ? filtered.map(u => <tr key={u.uid}>
          <td data-label="Usuario">{u.username}</td><td data-label="Rol">{roleText(u.role)}</td>
          <td data-label="Sucursal">{u.role === 'superadmin'?'Todas las sucursales':(sucMap[u.sucursalId]||'Sin asignar')}</td>
          <td data-label="Estado"><span className={`usuarios-badge ${u.disabled?'off':'on'}`}>{u.disabled?'Deshabilitado':'Activo'}</span>{u.bloqueadoHasta && <span className="usuarios-badge off" title="Bloqueado por intentos fallidos">Bloqueado hasta {horaText(u.bloqueadoHasta)}</span>}</td>
          <td data-label="Actualizado">{dateText(u.updatedAt)}</td>
          <td data-label="Acciones"><div className="usuarios-action">
            <AccionesMenu abierto={menuId===u.uid} label={`Acciones de ${u.username}`} onToggle={() => setMenuId(menuId===u.uid?'':u.uid)} onClose={cerrarMenu}>
              <button role="menuitem" onClick={() => open('detail',u)}>Ver detalle</button>{(me.role === 'superadmin' || u.role === 'viewer') && <button role="menuitem" onClick={() => open('edit',u)}>Editar usuario</button>}
              {(me.role === 'superadmin' || u.role === 'viewer') && <button role="menuitem" onClick={() => open('password',u)}>Cambiar contraseña</button>}
              {(me.role === 'superadmin' || u.role === 'viewer') && u.bloqueadoHasta && <button role="menuitem" onClick={() => desbloquear(u)}>Desbloquear</button>}
              {(me.role === 'superadmin' || u.role === 'viewer') && <button role="menuitem" onClick={() => toggle(u)}>{u.disabled?'Habilitar usuario':'Deshabilitar usuario'}</button>}
            </AccionesMenu></div></td>
        </tr>) : <tr><td colSpan="6">Sin usuarios para este filtro.</td></tr>}
      </tbody></table></div>
    </section>
    {modal && <div className="usuarios-backdrop" role="presentation" onMouseDown={close}><section className="usuarios-modal" role="dialog" aria-modal="true" aria-label={modal} onMouseDown={e=>e.stopPropagation()}>
      <header><div><span className="usuarios-modal-eyebrow">ADMINISTRACIÓN DE ACCESOS</span><h2>{modal==='create'?'Crear usuario':modal==='edit'?'Editar usuario':modal==='detail'?'Detalle de usuario':'Cambiar contraseña'}</h2><p>{modal==='create'?'Define su perfil y la sucursal donde trabajará.':modal==='edit'?'Actualiza los datos y el alcance de esta cuenta.':selected?.username}</p></div><button type="button" onClick={close} aria-label="Cerrar">×</button></header>
      {(modal==='create'||modal==='edit') && <form className="usuarios-form" onSubmit={save}>
        <label>Nombre de usuario<input value={form.username} onChange={e=>field('username',e.target.value)} required /></label>
        {modal==='create' && <label>Contraseña<div className="usuarios-password"><input type={showPassword?'text':'password'} value={form.password} minLength={MIN_PASSWORD} onChange={e=>field('password',e.target.value)} required /><button type="button" onClick={()=>setShowPassword(!showPassword)}>{showPassword?'Ocultar':'Mostrar'}</button></div></label>}
        {modal==='create' && <label className="usuarios-check"><input type="checkbox" checked={form.mustChangePassword} onChange={e=>field('mustChangePassword',e.target.checked)} /> Debe cambiar la contraseña al iniciar sesión</label>}
        <fieldset className="usuarios-role-group"><legend>Perfil de acceso</legend><div className="usuarios-role-options">{(me.role === 'superadmin' && todas ? ['viewer','admin','superadmin'] : [form.role]).map(r => <label className={`usuarios-role-option ${form.role===r?'is-selected':''}`} key={r}><input type="radio" name="user-role" value={r} checked={form.role===r} onChange={()=>field('role',r)} /><span><strong>{roleText(r)}</strong><small>{r==='superadmin'?'Todas las sucursales':r==='admin'?'Gestiona una sucursal':'Opera caja y ventas'}</small></span></label>)}</div></fieldset>
        <div className="usuarios-branch-field"><label id="usuario-sucursal-label" htmlFor="usuario-sucursal">Sucursal asignada</label>
          {form.role === 'superadmin' ? <div className="usuarios-scope-note"><strong>Acceso global</strong><span>Administra todas las sucursales y sus usuarios.</span></div>
            : todas ? <><SucursalSelector id="usuario-sucursal" labelId="usuario-sucursal-label" allowAll={false} sucursales={sucursales} value={form.sucursalId} onChange={id=>field('sucursalId',id)} /><small>Esta cuenta solo tendrá acceso a la sucursal seleccionada.</small></>
            : <div className="usuarios-scope-note"><strong>{nombreSucursal}</strong><span>Cuenta vinculada a esta sucursal.</span></div>}
        </div>
        <label className="usuarios-status-control"><span><strong>Estado de la cuenta</strong><small>{form.disabled?'El usuario no podrá iniciar sesión.':'El usuario puede iniciar sesión y trabajar.'}</small></span><input type="checkbox" role="switch" aria-label="Estado activo" checked={!form.disabled} onChange={e=>field('disabled',!e.target.checked)} /><span className="usuarios-switch-track" aria-hidden="true" /></label>
        <footer><button type="button" onClick={close}>Cancelar</button><button className="usuarios-primary" disabled={busy}>{modal==='create'?'Crear usuario':'Guardar cambios'}</button></footer>
      </form>}
      {modal==='detail' && selected && <div className="usuarios-detail"><p><b>Nombre:</b> {selected.username}</p><p><b>Rol:</b> {roleText(selected.role)}</p>
        <p><b>Sucursal:</b> {selected.role === 'superadmin'?'Todas las sucursales':(sucMap[selected.sucursalId]||'—')}</p><p><b>Estado:</b> {selected.disabled?'Deshabilitado':'Activo'}{selected.bloqueadoHasta?` · bloqueado hasta ${horaText(selected.bloqueadoHasta)}`:''}</p><p><b>Debe cambiar contraseña:</b> {selected.mustChangePassword?'Sí':'No'}</p>
        <p><b>Creado:</b> {dateText(selected.createdAt)}</p><p><b>Modificado:</b> {dateText(selected.updatedAt)}</p><p><b>Último acceso:</b> {dateText(selected.lastLoginAt)}</p>
        <h3>Cambios recientes</h3>{audit.length?audit.map((a,i)=><p key={i}>{dateText(a.createdAt)} · {accionText(a.accion)} · {a.actor||'Sistema'}</p>):<p>Sin cambios registrados.</p>}</div>}
      {modal==='password' && selected && <form className="usuarios-form" onSubmit={resetPassword}><p>Restablecer contraseña de {selected.username}</p>
        <label>Nueva contraseña<div className="usuarios-password"><input type={showPassword?'text':'password'} value={password} minLength={MIN_PASSWORD} onChange={e=>setPassword(e.target.value)} required /><button type="button" onClick={()=>setShowPassword(!showPassword)}>{showPassword?'Ocultar':'Mostrar'}</button></div></label>
        <label>Confirmar nueva contraseña<input type={showPassword?'text':'password'} value={confirmPassword} onChange={e=>setConfirmPassword(e.target.value)} required /></label>
        <label className="usuarios-check"><input type="checkbox" checked={mustChange} onChange={e=>setMustChange(e.target.checked)} /> Debe cambiar la contraseña al iniciar sesión</label>
        <small>La contraseña actual no se puede ver ni recuperar; solo se reemplaza por una nueva. Mínimo {MIN_PASSWORD} caracteres. Al restablecerla se cierran las sesiones abiertas del usuario.</small>
        <footer><button type="button" onClick={close}>Cancelar</button><button className="usuarios-primary" disabled={busy}>Actualizar contraseña</button></footer></form>}
    </section></div>}
  </main>;
}
