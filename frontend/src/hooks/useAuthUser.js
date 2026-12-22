import { useEffect, useState } from 'react';
import { fetchMe } from '../services/session';
import { getToken } from '../services/api';

/** Perfil del usuario autenticado, leído de la API (GET /auth/me). */
export function useAuthUser() {
  const [loading, setLoading] = useState(true);
  const [profile, setProfile] = useState(null); // { uid, username, role, sucursalId }

  useEffect(() => {
    let cancelled = false;
    (async () => {
      if (!getToken()) {
        if (!cancelled) { setProfile(null); setLoading(false); }
        return;
      }
      try {
        const me = await fetchMe();
        if (!cancelled) setProfile(me);
      } catch {
        if (!cancelled) setProfile(null);
      } finally {
        if (!cancelled) setLoading(false);
      }
    })();
    return () => { cancelled = true; };
  }, []);

  const role = profile?.role || 'viewer';
  const assignedSucursalId = profile?.sucursalId || null;
  const isAdmin = ['admin', 'superadmin'].includes(role);
  const isViewer = role === 'viewer';

  return {
    loading,
    user: profile ? { uid: profile.uid, username: profile.username } : null,
    profile: profile ? { ...profile, assignedSucursalId: profile.sucursalId } : null,
    role,
    isAdmin,
    isViewer,
    assignedSucursalId,
  };
}
