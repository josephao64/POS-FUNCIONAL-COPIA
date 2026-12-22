// src/auth/Login.jsx
import React, { useEffect, useState } from 'react';
import { useNavigate, useLocation } from 'react-router-dom';
import {
  createInitialSuperadmin,
  getSuperadminQuickLogin,
  isSuperadminBootstrapEnabled,
  isSuperadminQuickLoginEnabled,
  loginAndGetBackendToken,
} from '../auth/authService';

import './Login.css';
import 'bootstrap/dist/css/bootstrap.min.css';

export default function Login() {
  const navigate = useNavigate();
  const location = useLocation();
  const from = location.state?.from?.pathname || '/Finanzas';
  const githubVersion = (process.env.REACT_APP_VERSION || 'local').slice(0, 7);

  const [username, setUsername] = useState('');
  const [pwd, setPwd] = useState('');
  const [showPwd, setShowPwd] = useState(false);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [quickLoginEnabled, setQuickLoginEnabled] = useState(false);
  const [quickLoginBusy, setQuickLoginBusy] = useState(false);
  const [bootstrapEnabled, setBootstrapEnabled] = useState(false);
  const [bootstrapConfigured, setBootstrapConfigured] = useState(false);
  const [bootstrapOpen, setBootstrapOpen] = useState(false);
  const [bootstrapBusy, setBootstrapBusy] = useState(false);
  const [bootstrapToken, setBootstrapToken] = useState('');
  const [bootstrapPassword, setBootstrapPassword] = useState('');
  const [bootstrapPasswordConfirm, setBootstrapPasswordConfirm] = useState('');
  const [success, setSuccess] = useState('');
  const [remember, setRemember] = useState(() => !!localStorage.getItem('remember_username'));

  // Recordar usuario (preferencia del usuario)
  useEffect(() => {
    try {
      const remembered = localStorage.getItem('remember_username');
      if (remembered) setUsername(remembered);
    } catch {}
  }, []);

  useEffect(() => {
    let mounted = true;
    isSuperadminBootstrapEnabled().then(state => {
      if (mounted) {
        setBootstrapEnabled(state.enabled);
        setBootstrapConfigured(state.configured);
      }
    }).catch(() => {
      if (mounted) setBootstrapEnabled(false);
    });
    return () => { mounted = false; };
  }, []);

  useEffect(() => {
    let mounted = true;
    isSuperadminQuickLoginEnabled().then(enabled => {
      if (mounted) setQuickLoginEnabled(enabled);
    }).catch(() => {
      if (mounted) setQuickLoginEnabled(false);
    });
    return () => { mounted = false; };
  }, []);

  const fillSuperadminCredentials = async () => {
    if (quickLoginBusy || busy) return;
    setQuickLoginBusy(true);
    setErr('');
    try {
      const credentials = await getSuperadminQuickLogin();
      setUsername(credentials.username);
      setPwd(credentials.password);
      window.setTimeout(() => document.querySelector('.login-shell button[type="submit"]')?.focus(), 0);
    } catch (e) {
      setErr(e?.message || 'No se pudieron cargar las credenciales de superadmin.');
    } finally {
      setQuickLoginBusy(false);
    }
  };

  const onCreateInitialSuperadmin = async (e) => {
    e.preventDefault();
    if (bootstrapBusy) return;
    setErr('');
    setSuccess('');
    if (bootstrapPassword.length < 10) {
      setErr('La contraseña debe tener al menos 10 caracteres.');
      return;
    }
    if (bootstrapPassword !== bootstrapPasswordConfirm) {
      setErr('Las contraseñas no coinciden.');
      return;
    }

    try {
      setBootstrapBusy(true);
      const created = await createInitialSuperadmin(bootstrapToken, bootstrapPassword);
      setUsername(created.username);
      setPwd(bootstrapPassword);
      setBootstrapEnabled(false);
      setBootstrapOpen(false);
      setBootstrapToken('');
      setBootstrapPassword('');
      setBootstrapPasswordConfirm('');
      setSuccess('Cuenta superadmin creada. Ya puedes iniciar sesión con estas credenciales.');
    } catch (e2) {
      setErr(e2?.message || 'No se pudo crear el superadmin inicial.');
    } finally {
      setBootstrapBusy(false);
    }
  };

  const onSubmit = async (e) => {
    e.preventDefault();
    if (busy) return;
    setErr('');

    if (!username.trim() || !pwd) {
      setErr('Completa todos los campos.');
      return;
    }

    try {
      setBusy(true);
      if (remember) localStorage.setItem('remember_username', username.trim());
      else localStorage.removeItem('remember_username');

      const data = await loginAndGetBackendToken(username.trim(), pwd);
      navigate(data.mustChangePassword ? '/cambiar-contrasena' : from, { replace: true });
    } catch (e) {
      if (e?.status === 401) setErr('Credenciales inválidas. Verifica usuario y contraseña.');
      else if (e?.status === 403) setErr(e.message || 'Tu cuenta está deshabilitada. Contacta al administrador.');
      else if (e?.status === 429) setErr(e.message || 'Demasiados intentos fallidos. Intenta más tarde.');
      else if (e instanceof TypeError) setErr('Fallo de red. Revisa tu conexión.');
      else setErr(e?.message || 'Error en el login.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="login-shell">
      <div className="login-frame">
        <aside className="hero">
          <div className="hero-inner">
            <div className="hero-badge">
              <img src="/img/sistemi-restaurante-logo.png" alt="SISTEMI Restaurante" className="brand-logo"/>
            </div>
            <div className="hero-brand">CONTROL PARA RESTAURANTES</div>
            <h1 className="hero-title">Tu operación, siempre en orden.</h1>
          </div>
          <div className="hero-pattern" aria-hidden />
        </aside>

        <main className="form-area">
          <div className="form-card">
            <h2 className="form-title">Iniciar sesión</h2>

            {err && <div className="alert alert-danger py-2 small mb-3">{err}</div>}
            {success && <div className="alert alert-success py-2 small mb-3">{success}</div>}

            <form onSubmit={onSubmit} noValidate>
              {quickLoginEnabled && <button
                type="button"
                className="login-superadmin-fill"
                onClick={fillSuperadminCredentials}
                disabled={busy || quickLoginBusy}
              >
                {quickLoginBusy ? 'Cargando acceso…' : 'Usar credenciales superadmin'}
              </button>}
              {bootstrapEnabled && <button
                type="button"
                className="login-superadmin-bootstrap-trigger"
                onClick={() => { setBootstrapOpen(s => !s); setErr(''); setSuccess(''); }}
                disabled={busy || bootstrapBusy}
              >
                {bootstrapOpen ? 'Cerrar configuración inicial' : 'Crear superadmin inicial'}
              </button>}

              {/* Usuario */}
              <div className="mb-3">
                <label className="form-label" htmlFor="usernameInput">Usuario</label>
                <div className="input-with-icon">
                  <span className="icon" aria-hidden="true">
                    <svg width="20" height="20" viewBox="0 0 24 24" fill="var(--brand-dark)">
                      <path d="M12 12c2.76 0 5-2.69 5-6s-2.24-6-5-6-5 2.69-5 6 2.24 6 5 6Zm0 2c-4.42 0-8 3.13-8 7v1h16v-1c0-3.87-3.58-7-8-7Z"/>
                    </svg>
                  </span>
                  <input
                    id="usernameInput"
                    type="text"
                    className="form-control"
                    placeholder="Usuario"
                    value={username}
                    onChange={(e) => setUsername(e.target.value)}
                    autoComplete="username"
                    required
                    disabled={busy}
                  />
                </div>
              </div>

              {/* Password */}
              <div className="mb-2">
                <label className="form-label" htmlFor="password">Contraseña</label>
                <div className="input-with-icon">
                  <span className="icon" aria-hidden="true">
                    <svg width="20" height="20" viewBox="0 0 24 24" fill="var(--brand-dark)">
                      <path d="M17 9V7a5 5 0 0 0-10 0v2H5v13h14V9h-2Zm-8 0V7a3 3 0 0 1 6 0v2H9Zm3 5a2 2 0 1 0 0-4 2 2 0 0 0 0 4Z"/>
                    </svg>
                  </span>
                  <input
                    id="password"
                    type={showPwd ? 'text' : 'password'}
                    className="form-control"
                    value={pwd}
                    onChange={(e) => setPwd(e.target.value)}
                    autoComplete="current-password"
                    required
                    disabled={busy}
                    placeholder="••••••••"
                  />
                  <button
                    type="button"
                    className="toggle-pass"
                    onClick={() => setShowPwd(s => !s)}
                    aria-label={showPwd ? 'Ocultar contraseña' : 'Mostrar contraseña'}
                    title={showPwd ? 'Ocultar contraseña' : 'Mostrar contraseña'}
                    disabled={busy}
                  >
                    {showPwd ? (
                      <svg width="20" height="20" viewBox="0 0 24 24" fill="var(--brand-dark)">
                        <path d="M2 2l20 20-1.5 1.5L18 19.5c-1.8 1-3.8 1.5-6 1.5-5.5 0-10-3.5-12-9 1-2.7 2.7-4.9 4.8-6.5L.5 3.5 2 2Zm5.7 5.7C9.3 7 10.6 6.5 12 6.5c4.1 0 7.5 2.4 9.2 6-1 2.3-2.6 4-4.6 5.1l-2.3-2.3A4.5 4.5 0 0 0 9 9l-1.3-1.3Z"/>
                      </svg>
                    ) : (
                      <svg width="20" height="20" viewBox="0 0 24 24" fill="var(--brand-dark)">
                        <path d="M12 5c-5 0-9.3 3-11 7 1.7 4 6 7 11 7s9.3-3 11-7c-1.7-4-6-7-11-7Zm0 12a5 5 0 1 1 0-10 5 5 0 0 1 0 10Zm0-2.5a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5Z"/>
                      </svg>
                    )}
                  </button>
                </div>
              </div>

              {/* Recordar usuario (sin recuperación de contraseña: la restablece un administrador en Usuarios) */}
              <div className="remember-row">
                <div className="form-check m-0">
                  <input
                    id="rememberMe"
                    className="form-check-input"
                    type="checkbox"
                    checked={remember}
                    onChange={(e) => setRemember(e.target.checked)}
                    disabled={busy}
                  />
                  <label className="form-check-label" htmlFor="rememberMe">Recordar usuario</label>
                </div>
              </div>

              <button type="submit" className="btn btn-primary w-100" disabled={busy || quickLoginBusy}>
                {busy ? (
                  <>
                    <span className="spinner-border spinner-border-sm me-2" role="status" aria-hidden="true"></span>
                    Ingresando…
                  </>
                ) : 'Ingresar al sistema'}
              </button>
            </form>

            {bootstrapOpen && bootstrapEnabled && (
              <section className="login-bootstrap-panel" aria-labelledby="bootstrap-title">
                <h3 id="bootstrap-title">Crear cuenta superadmin</h3>
                {!bootstrapConfigured ? (
                  <p className="login-bootstrap-not-ready">El botón está listo, pero el servidor debe configurar primero <code>SUPERADMIN_BOOTSTRAP_TOKEN</code> en su archivo privado de entorno.</p>
                ) : <>
                <p>Escribe el código privado del servidor y define la contraseña de la cuenta inicial.</p>
                <form onSubmit={onCreateInitialSuperadmin}>
                  <label className="form-label" htmlFor="bootstrap-token">Código de inicialización</label>
                  <input
                    id="bootstrap-token"
                    className="form-control"
                    type="password"
                    autoComplete="off"
                    value={bootstrapToken}
                    onChange={e => setBootstrapToken(e.target.value)}
                    required
                    disabled={bootstrapBusy}
                  />
                  <label className="form-label" htmlFor="bootstrap-password">Nueva contraseña</label>
                  <input
                    id="bootstrap-password"
                    className="form-control"
                    type="password"
                    autoComplete="new-password"
                    minLength={10}
                    value={bootstrapPassword}
                    onChange={e => setBootstrapPassword(e.target.value)}
                    required
                    disabled={bootstrapBusy}
                  />
                  <label className="form-label" htmlFor="bootstrap-password-confirm">Confirmar contraseña</label>
                  <input
                    id="bootstrap-password-confirm"
                    className="form-control"
                    type="password"
                    autoComplete="new-password"
                    minLength={10}
                    value={bootstrapPasswordConfirm}
                    onChange={e => setBootstrapPasswordConfirm(e.target.value)}
                    required
                    disabled={bootstrapBusy}
                  />
                  <button className="btn btn-primary w-100" type="submit" disabled={bootstrapBusy || busy}>
                    {bootstrapBusy ? 'Creando superadmin…' : 'Crear cuenta superadmin'}
                  </button>
                </form>
                </>}
              </section>
            )}
          </div>
          <footer className="login-footer">
            <div className="login-attribution"><span>Desarrollado por</span>
              <img src="/img/sistemi-restaurante-icon.png" alt="" />
              <strong>SISTEMI · sistemi.com.gt</strong></div>
            <small className="login-version">Versión 1.1.0 · {githubVersion}</small>
          </footer>
        </main>
      </div>
    </div>
  );
}
