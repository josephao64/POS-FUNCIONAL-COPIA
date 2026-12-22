const AlertasArea = (() => {
  const tones = {
    Clasico: ['square', [660, 880, 660]],
    Campana: ['sine', [1320, 990, 660]],
    Ascendente: ['triangle', [440, 660, 1100]]
  };

  function play(audio, tone = 'Clasico', volume = 60, delay = 0) {
    if (audio?.state !== 'running' || !volume) return;
    const [type, notes] = tones[tone] || tones.Clasico;
    const osc = audio.createOscillator(), gain = audio.createGain();
    const now = audio.currentTime + delay, level = volume * .006;
    osc.type = type;
    notes.forEach((frequency, i) => osc.frequency.setValueAtTime(frequency, now + i * .22));
    gain.gain.setValueAtTime(.0001, now);
    gain.gain.linearRampToValueAtTime(level, now + .03);
    gain.gain.setValueAtTime(level, now + .58);
    gain.gain.exponentialRampToValueAtTime(.0001, now + .72);
    osc.connect(gain).connect(audio.destination);
    osc.onended = () => { osc.disconnect(); gain.disconnect(); };
    osc.start(now);
    osc.stop(now + .73);
    return osc;
  }

  function monitor() {
    const active = new Map();
    let scope;
    return (audio, station, rows) => {
      const groups = new Map();
      for (const row of rows) {
        if (row.estado !== 'Pendiente' || row.metodoEntrega === 'Impresion' ||
            !row.sonidoNuevaOrden || !row.volumenAlerta || audio?.state !== 'running') continue;
        if (!groups.has(row.areaId)) groups.set(row.areaId, { settings: row, ids: new Set() });
        groups.get(row.areaId).ids.add(row.id);
      }
      for (const [id, entry] of active) {
        if (scope !== station || !groups.has(id)) {
          clearTimeout(entry.timer);
          entry.osc?.stop();
          active.delete(id);
        }
      }
      scope = station;
      let delay = 0;
      for (const [id, { settings, ids }] of groups) {
        const entry = active.get(id) || { ids: new Set() };
        const incoming = [...ids].some(key => !entry.ids.has(key));
        const changed = entry.interval !== settings.intervaloMs;
        const restart = entry.audio !== audio;
        entry.audio = audio;
        entry.ids = ids;
        entry.interval = settings.intervaloMs;
        entry.settings = settings;
        active.set(id, entry);
        function ring(offset = 0) {
          if (active.get(id) !== entry) return;
          if (audio.state !== 'running') {
            active.delete(id);
            return;
          }
          entry.osc?.stop();
          entry.osc = play(audio, entry.settings.tonoAlerta, entry.settings.volumenAlerta, offset);
          entry.timer = setTimeout(ring, entry.interval + offset * 1000);
        }
        if (incoming || changed || restart) {
          clearTimeout(entry.timer);
          if (incoming || restart) {
            ring(delay);
            delay += .78;
          } else entry.timer = setTimeout(ring, entry.interval);
        }
      }
    };
  }
  return { play, monitor };
})();
