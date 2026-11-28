/* MediaStats dashboard. A dependency-free component mounted directly into the Emby/Jellyfin plugin page (see MediaStatsApp.mount). */
(function () {
  'use strict';

  var C = window.MSCharts;
  var esc = C.esc;

  // ------------------------------------------------------------------ icons (Lucide, ISC licence)
  var ICONS = {
    overview: '<rect x="3" y="3" width="7" height="9" rx="1"/><rect x="14" y="3" width="7" height="5" rx="1"/><rect x="14" y="12" width="7" height="9" rx="1"/><rect x="3" y="16" width="7" height="5" rx="1"/>',
    users: '<path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M22 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>',
    user: '<path d="M19 21v-2a4 4 0 0 0-4-4H9a4 4 0 0 0-4 4v2"/><circle cx="12" cy="7" r="4"/>',
    library: '<path d="m16 6 4 14"/><path d="M12 6v14"/><path d="M8 8v12"/><path d="M4 4v16"/>',
    playback: '<rect x="2" y="3" width="20" height="14" rx="2"/><path d="M12 17v4"/><path d="M8 21h8"/><path d="m10 7 5 3-5 3z"/>',
    flame: '<path d="M8.5 14.5A2.5 2.5 0 0 0 11 12c0-1.38-.5-2-1-3-1.07-2.14-.22-4.05 2-6 .5 2.5 2 4.9 4 6.5 2 1.6 3 3.5 3 5.5a7 7 0 1 1-14 0c0-1.15.43-2.29 1-3a2.5 2.5 0 0 0 2.5 2.5z"/>',
    activity: '<path d="M22 12h-4l-3 9L9 3l-3 9H2"/>',
    download: '<path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><path d="m7 10 5 5 5-5"/><path d="M12 15V3"/>',
    settings: '<path d="M20 7h-9"/><path d="M14 17H5"/><circle cx="17" cy="17" r="3"/><circle cx="7" cy="7" r="3"/>',
    calendar: '<rect x="3" y="4" width="18" height="18" rx="2"/><path d="M16 2v4"/><path d="M8 2v4"/><path d="M3 10h18"/>',
    chevronDown: '<path d="m6 9 6 6 6-6"/>',
    chevronLeft: '<path d="m15 18-6-6 6-6"/>',
    refresh: '<path d="M3 12a9 9 0 0 1 9-9 9.75 9.75 0 0 1 6.74 2.74L21 8"/><path d="M21 3v5h-5"/><path d="M21 12a9 9 0 0 1-9 9 9.75 9.75 0 0 1-6.74-2.74L3 16"/><path d="M8 16H3v5"/>',
    sun: '<circle cx="12" cy="12" r="4"/><path d="M12 2v2"/><path d="M12 20v2"/><path d="m4.93 4.93 1.41 1.41"/><path d="m17.66 17.66 1.41 1.41"/><path d="M2 12h2"/><path d="M20 12h2"/><path d="m6.34 17.66-1.41 1.41"/><path d="m19.07 4.93-1.41 1.41"/>',
    moon: '<path d="M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9Z"/>',
    external: '<path d="M15 3h6v6"/><path d="M10 14 21 3"/><path d="M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6"/>',
    film: '<rect x="2" y="2" width="20" height="20" rx="2.18"/><path d="M7 2v20"/><path d="M17 2v20"/><path d="M2 12h20"/><path d="M2 7h5"/><path d="M2 17h5"/><path d="M17 17h5"/><path d="M17 7h5"/>',
    tv: '<rect x="2" y="7" width="20" height="15" rx="2"/><path d="m17 2-5 5-5-5"/>',
    music: '<path d="M9 18V5l12-2v13"/><circle cx="6" cy="18" r="3"/><circle cx="18" cy="16" r="3"/>',
    clock: '<circle cx="12" cy="12" r="10"/><path d="M12 6v6l4 2"/>',
    x: '<path d="M18 6 6 18"/><path d="m6 6 12 12"/>',
    search: '<circle cx="11" cy="11" r="8"/><path d="m21 21-4.3-4.3"/>',
    info: '<circle cx="12" cy="12" r="10"/><path d="M12 16v-4"/><path d="M12 8h.01"/>',
    alert: '<path d="m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3"/><path d="M12 9v4"/><path d="M12 17h.01"/>',
    zap: '<path d="M13 2 3 14h9l-1 8 10-12h-9l1-8z"/>',
    drive: '<path d="M22 12H2"/><path d="M5.45 5.11 2 12v6a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-6l-3.45-6.89A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11z"/><path d="M6 16h.01"/><path d="M10 16h.01"/>',
    database: '<ellipse cx="12" cy="5" rx="9" ry="3"/><path d="M3 5v14a9 3 0 0 0 18 0V5"/><path d="M3 12a9 3 0 0 0 18 0"/>',
    play: '<circle cx="12" cy="12" r="10"/><path d="m10 8 6 4-6 4z"/>',
    check: '<circle cx="12" cy="12" r="10"/><path d="m9 12 2 2 4-4"/>',
    stop: '<circle cx="12" cy="12" r="10"/><rect x="9" y="9" width="6" height="6" rx="1"/>',
    plus: '<circle cx="12" cy="12" r="10"/><path d="M8 12h8"/><path d="M12 8v8"/>',
    menu: '<path d="M4 12h16"/><path d="M4 6h16"/><path d="M4 18h16"/>',
    chart: '<path d="M3 3v18h18"/><path d="M18 17V9"/><path d="M13 17V5"/><path d="M8 17v-3"/>',
    up: '<path d="m18 15-6-6-6 6"/>',
    down: '<path d="m6 9 6 6 6-6"/>',
    trophy: '<path d="M6 9H4.5a2.5 2.5 0 0 1 0-5H6"/><path d="M18 9h1.5a2.5 2.5 0 0 0 0-5H18"/><path d="M4 22h16"/><path d="M10 14.66V17c0 .55-.47.98-.97 1.21C7.85 18.75 7 20.24 7 22"/><path d="M14 14.66V17c0 .55.47.98.97 1.21C16.15 18.75 17 20.24 17 22"/><path d="M18 2H6v7a6 6 0 0 0 12 0V2Z"/>',
    pause: '<rect x="14" y="4" width="4" height="16" rx="1"/><rect x="6" y="4" width="4" height="16" rx="1"/>',
    trash: '<path d="M3 6h18"/><path d="M19 6v14c0 1-1 2-2 2H7c-1 0-2-1-2-2V6"/><path d="M8 6V4c0-1 1-2 2-2h4c1 0 2 1 2 2v2"/>',
    monitor: '<rect x="2" y="3" width="20" height="14" rx="2"/><path d="M8 21h8"/><path d="M12 17v4"/>',
    missing: '<path d="M10.1 2.182a10 10 0 0 1 3.8 0"/><path d="M13.9 21.818a10 10 0 0 1-3.8 0"/><path d="M17.609 3.721a10 10 0 0 1 2.69 2.7"/><path d="M2.182 13.9a10 10 0 0 1 0-3.8"/><path d="M20.279 17.609a10 10 0 0 1-2.7 2.69"/><path d="M21.818 10.1a10 10 0 0 1 0 3.8"/><path d="M3.721 6.391a10 10 0 0 1 2.7-2.69"/><path d="M6.391 20.279a10 10 0 0 1-2.69-2.7"/>',
    image: '<rect x="3" y="3" width="18" height="18" rx="2"/><circle cx="9" cy="9" r="2"/><path d="m21 15-3.09-3.09a2 2 0 0 0-2.82 0L6 21"/>',
  };

  function icon(name, cls) {
    return '<svg class="i' + (cls ? ' ' + cls : '') + '" viewBox="0 0 24 24" aria-hidden="true">' + (ICONS[name] || '') + '</svg>';
  }

  // ------------------------------------------------------------------ storage (per-viewer conveniences only)
  function lsGet(k) { try { return localStorage.getItem('mediastats.' + k); } catch (e) { return null; } }
  function lsSet(k, v) { try { localStorage.setItem('mediastats.' + k, v); } catch (e) { /* ignore */ } }

  // ------------------------------------------------------------------ formatting
  var nf = new Intl.NumberFormat();
  function fmtNum(v) { return v == null ? '–' : nf.format(Math.round(v)); }
  function fmtCompact(v) {
    if (v == null) return '–';
    if (Math.abs(v) >= 1e6) return (v / 1e6).toFixed(1).replace(/\.0$/, '') + 'M';
    if (Math.abs(v) >= 1e4) return (v / 1e3).toFixed(1).replace(/\.0$/, '') + 'k';
    return nf.format(Math.round(v));
  }
  function fmtDur(sec) {
    if (sec == null) return '–';
    sec = Math.max(0, Math.round(sec));
    if (sec < 60) return sec + 's';
    var m = Math.floor(sec / 60), h = Math.floor(m / 60), d = Math.floor(h / 24);
    if (d >= 2) return nf.format(d) + 'd ' + (h % 24) + 'h';
    if (h >= 1) return h + 'h ' + (m % 60) + 'm';
    return m + 'm';
  }
  function fmtHours(sec) {
    var h = (sec || 0) / 3600;
    return h >= 100 ? nf.format(Math.round(h)) + 'h' : h >= 10 ? h.toFixed(0) + 'h' : h >= 1 ? h.toFixed(1) + 'h' : Math.round(h * 60) + 'm';
  }
  function fmtHoursAxis(sec) { var h = sec / 3600; return h >= 10 || h === 0 ? Math.round(h) + 'h' : h.toFixed(1) + 'h'; }
  function fmtBytes(b) {
    if (!b) return '0 B';
    var u = ['B', 'KB', 'MB', 'GB', 'TB', 'PB'], i = Math.min(u.length - 1, Math.floor(Math.log(b) / Math.log(1024)));
    return (b / Math.pow(1024, i)).toFixed(i >= 3 ? 2 : 0).replace(/\.00$/, '') + ' ' + u[i];
  }
  function fmtTicks(t) { return t ? fmtDur(t / 1e7) : '–'; }
  function fmtPct(v, d) { return v == null ? '–' : (+v).toFixed(d == null ? 1 : d).replace(/\.0$/, '') + '%'; }
  function dt(unix) { return new Date(unix * 1000); }
  function fmtDate(unix) { return unix ? dt(unix).toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' }) : '–'; }
  function fmtDateTime(unix) { return unix ? dt(unix).toLocaleString(undefined, { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) : '–'; }
  function fmtTime(unix) { return dt(unix).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' }); }
  /** Bucket timestamps from the server are local-day numbers expressed as UTC midnights. */
  function fmtBucket(unix, bucket) {
    var d = dt(unix);
    if (bucket === 'month') return d.toLocaleDateString(undefined, { timeZone: 'UTC', month: 'short', year: 'numeric' });
    return d.toLocaleDateString(undefined, { timeZone: 'UTC', day: 'numeric', month: 'short' });
  }
  function fmtBucketLong(unix, bucket) {
    var d = dt(unix);
    if (bucket === 'month') return d.toLocaleDateString(undefined, { timeZone: 'UTC', month: 'long', year: 'numeric' });
    if (bucket === 'week') return 'Week of ' + d.toLocaleDateString(undefined, { timeZone: 'UTC', day: 'numeric', month: 'short', year: 'numeric' });
    return d.toLocaleDateString(undefined, { timeZone: 'UTC', weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' });
  }
  function fmtRel(unix) {
    if (!unix) return 'Never';
    var s = Date.now() / 1000 - unix;
    if (s < 60) return 'Just now';
    if (s < 3600) return Math.floor(s / 60) + 'm ago';
    if (s < 86400) return Math.floor(s / 3600) + 'h ago';
    if (s < 86400 * 30) return Math.floor(s / 86400) + 'd ago';
    return fmtDate(unix);
  }
  var DAYS = [0, 1, 2, 3, 4, 5, 6].map(function (d) { return new Date(Date.UTC(2023, 0, 1 + d)).toLocaleDateString(undefined, { weekday: 'short', timeZone: 'UTC' }); });
  function hourLabel(h) { return new Date(Date.UTC(2023, 0, 1, h)).toLocaleTimeString(undefined, { hour: 'numeric', timeZone: 'UTC' }).replace(':00', ''); }
  /** Monday-first unless the locale's week starts on Sunday. */
  var WEEK_ORDER = (function () {
    try { var wi = new Intl.Locale(navigator.language).weekInfo || new Intl.Locale(navigator.language).getWeekInfo(); if (wi && wi.firstDay === 7) return [0, 1, 2, 3, 4, 5, 6]; } catch (e) { /* default */ }
    return [1, 2, 3, 4, 5, 6, 0];
  })();

  var TYPE_LABELS = { Movie: 'Movies', Episode: 'TV episodes', Audio: 'Music', MusicVideo: 'Music videos', TvChannel: 'Live TV', Video: 'Videos', AudioBook: 'Audiobooks', Recording: 'Recordings', Trailer: 'Trailers', Series: 'Series', MusicAlbum: 'Albums', Unknown: 'Other' };
  var TYPE_COLORS = { Movie: 'var(--s1)', Episode: 'var(--s2)', Audio: 'var(--s3)', MusicVideo: 'var(--s4)', TvChannel: 'var(--s5)', Video: 'var(--s6)', AudioBook: 'var(--s7)', Recording: 'var(--s8)' };
  function typeLabel(t) { return TYPE_LABELS[t] || t || 'Other'; }
  function typeColor(t) { return TYPE_COLORS[t] || 'var(--prev)'; }
  var METHOD_COLORS = { DirectPlay: 'var(--s3)', DirectStream: 'var(--s1)', Transcode: 'var(--s2)', Unknown: 'var(--prev)' };
  var METHOD_LABELS = { DirectPlay: 'Direct play', DirectStream: 'Direct stream', Transcode: 'Transcode', Unknown: 'Unknown' };
  function humanize(s) { return String(s || '').replace(/([a-z])([A-Z])/g, '$1 $2'); }

  // ------------------------------------------------------------------ auth & API
  var state = { host: null, rootEl: null, path: null, status: null, range: null };

  // The dashboard runs inside the Emby/Jellyfin web client and uses its ApiClient for the
  // server address, the signed-in session and URL building. Nothing is served from a separate site.
  function host() {
    return state.host || window.ApiClient || null;
  }

  function token() {
    var h = host();
    try { return h && typeof h.accessToken === 'function' ? h.accessToken() : null; } catch (e) { return null; }
  }

  function serverUrl(path, params) {
    var clean = {};
    Object.keys(params || {}).forEach(function (k) { if (params[k] != null && params[k] !== '') clean[k] = params[k]; });
    var h = host();
    if (h && typeof h.getUrl === 'function') return h.getUrl(path, clean);
    var q = Object.keys(clean).map(function (k) { return encodeURIComponent(k) + '=' + encodeURIComponent(clean[k]); }).join('&');
    return '/' + path + (q ? '?' + q : '');
  }

  function apiUrl(endpoint, params) {
    var p = { endpoint: endpoint };
    for (var k in params || {}) p[k] = params[k];
    return serverUrl('MediaStats/Api', p);
  }

  function headers() {
    var h = { Accept: 'application/json' };
    var t = token();
    if (t) { h['X-Emby-Token'] = t; h['Authorization'] = 'MediaBrowser Token="' + t + '"'; }
    return h;
  }

  function ApiError(status, message) { this.status = status; this.message = message; }

  function api(endpoint, params, method, body) {
    var init = { method: method || 'GET', headers: headers(), credentials: 'same-origin' };
    if (body !== undefined) { init.body = JSON.stringify(body); init.headers['Content-Type'] = 'text/plain; charset=utf-8'; } // plain text: the server must not pre-parse the body
    return fetch(apiUrl(endpoint, params), init).then(function (r) {
      return r.text().then(function (t) {
        var data = null;
        try { data = t ? JSON.parse(t) : null; } catch (e) { /* not json */ }
        if (!r.ok) throw new ApiError(r.status, (data && data.error) || (r.status === 401 ? 'Not signed in' : r.status === 403 ? 'Administrator access is required' : 'Request failed (' + r.status + ')'));
        return data;
      });
    });
  }

  /** Authenticated download (export/backup): fetch → blob → save. */
  function download(endpoint, params) {
    toast('Preparing download…');
    return fetch(apiUrl(endpoint, params), { headers: headers(), credentials: 'same-origin' }).then(function (r) {
      if (!r.ok) return r.text().then(function (t) { var d = null; try { d = JSON.parse(t); } catch (e) { /* */ } throw new ApiError(r.status, (d && d.error) || 'Download failed'); });
      var cd = r.headers.get('Content-Disposition') || '';
      var m = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(cd);
      var name = m ? decodeURIComponent(m[1]) : 'mediastats-export';
      return r.blob().then(function (b) {
        var a = document.createElement('a');
        a.href = URL.createObjectURL(b);
        a.download = name;
        document.body.appendChild(a);
        a.click();
        setTimeout(function () { URL.revokeObjectURL(a.href); a.remove(); }, 2000);
        toast('Downloaded ' + name);
      });
    }).catch(function (e) { toast(e.message || 'Download failed', true); });
  }

  var toastTimer;
  function toast(msg, err) {
    var t = byId('ms-toast');
    t.textContent = msg;
    t.className = 'toast' + (err ? ' err' : '');
    t.hidden = false;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(function () { t.hidden = true; }, err ? 6000 : 3000);
  }

  // ------------------------------------------------------------------ images
  function imgUrl(id, h) { return serverUrl('Items/' + encodeURIComponent(id) + '/Images/Primary', { maxHeight: h || 360, quality: 85 }); }
  function userImgUrl(u) {
    var id = u.id || u.userId;
    if (state.status && state.status.platform === 'Jellyfin') return serverUrl('UserImage', { userId: id, height: 128, quality: 90, tag: u.imageTag });
    return serverUrl('Users/' + encodeURIComponent(id) + '/Images/Primary', { height: 128, quality: 90, tag: u.imageTag });
  }
  /** Poster for a content row: series art for episodes, item art otherwise. */
  function posterFor(r, cls) {
    var id = r.seriesId && (r.type === 'Episode' || r.itemType === 'Episode') ? r.seriesId : (r.id || r.itemId);
    var fb = r.type === 'Audio' || r.itemType === 'Audio' ? 'music' : r.type === 'Episode' || r.type === 'Series' ? 'tv' : 'film';
    if (!id) return '<div class="poster poster-fallback ' + (cls || '') + '">' + icon(fb) + '</div>';
    return '<img class="poster ' + (cls || '') + '" loading="lazy" alt="" src="' + esc(imgUrl(id)) + '" data-fallback="' + fb + '">';
  }
  function initials(name) { return esc(String(name || '?').trim().split(/\s+/).map(function (p) { return p[0]; }).slice(0, 2).join('').toUpperCase()); }
  function avatar(u, lg) {
    var cls = 'avatar' + (lg ? ' lg' : '');
    if (u.hasImage) return '<img class="' + cls + '" alt="" loading="lazy" src="' + esc(userImgUrl(u)) + '" data-initials="' + initials(u.name || u.userName) + '">';
    return '<span class="' + cls + '" aria-hidden="true">' + initials(u.name || u.userName) + '</span>';
  }
  document.addEventListener('error', function (e) {
    var t = e.target;
    if (!t || t.tagName !== 'IMG' || !t.closest('.ms-root')) return;
    if (t.dataset.fallback) {
      var d = document.createElement('div');
      d.className = t.className + ' poster-fallback';
      d.innerHTML = icon(t.dataset.fallback);
      t.replaceWith(d);
    } else if (t.dataset.initials) {
      var s = document.createElement('span');
      s.className = t.className;
      s.textContent = t.dataset.initials;
      t.replaceWith(s);
    }
  }, true);

  function itemTitle(r) {
    if ((r.type === 'Episode' || r.itemType === 'Episode') && r.seriesName) {
      var se = r.season != null && r.episode != null ? ' · S' + pad(r.season) + 'E' + pad(r.episode) : '';
      return { t: r.seriesName, s: (r.name || '') + se };
    }
    if ((r.type === 'Audio' || r.itemType === 'Audio') && r.artist) return { t: r.name, s: r.artist + (r.album ? ' · ' + r.album : '') };
    return { t: r.name || r.itemName || 'Unknown item', s: r.year ? String(r.year) : typeLabel(r.type) };
  }
  function pad(n) { return (n < 10 ? '0' : '') + n; }

  // ------------------------------------------------------------------ date range
  var PRESETS = [
    { id: 'today', label: 'Today' },
    { id: 'yesterday', label: 'Yesterday' },
    { id: '7d', label: 'Last 7 days' },
    { id: '30d', label: 'Last 30 days' },
    { id: '90d', label: 'Last 90 days' },
    { id: 'year', label: 'This year' },
    { id: 'all', label: 'All time' },
  ];

  function startOfDay(d) { return new Date(d.getFullYear(), d.getMonth(), d.getDate()); }
  function addDays(d, n) { return new Date(d.getFullYear(), d.getMonth(), d.getDate() + n); }
  function unix(d) { return Math.floor(d.getTime() / 1000); }

  function computeRange(r) {
    var today = startOfDay(new Date()), tomorrow = addDays(today, 1);
    var from, to = tomorrow;
    switch (r.id) {
      case 'today': from = today; break;
      case 'yesterday': from = addDays(today, -1); to = today; break;
      case '7d': from = addDays(today, -6); break;
      case '90d': from = addDays(today, -89); break;
      case 'year': from = new Date(today.getFullYear(), 0, 1); break;
      case 'all': return { from: 0, to: unix(tomorrow), label: 'All time' };
      case 'custom':
        var a = parseDate(r.from), b = parseDate(r.to);
        if (a && b && b >= a) return { from: unix(a), to: unix(addDays(b, 1)), label: a.toLocaleDateString(undefined, { day: 'numeric', month: 'short' }) + ' – ' + b.toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' }) };
        from = addDays(today, -29); break;
      default: from = addDays(today, -29);
    }
    var p = PRESETS.filter(function (x) { return x.id === r.id; })[0];
    return { from: unix(from), to: unix(to), label: p ? p.label : 'Last 30 days' };
  }
  function parseDate(s) { var m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(s || ''); return m ? new Date(+m[1], +m[2] - 1, +m[3]) : null; }
  function isoDate(d) { return d.getFullYear() + '-' + pad(d.getMonth() + 1) + '-' + pad(d.getDate()); }

  function loadRange() {
    try { var r = JSON.parse(lsGet('range') || 'null'); if (r && r.id) return r; } catch (e) { /* ignore */ }
    return { id: '30d' };
  }
  function rangeParams(extra) {
    var r = computeRange(state.range);
    var p = { from: r.from, to: r.to, tz: -new Date().getTimezoneOffset() };
    for (var k in extra || {}) p[k] = extra[k];
    return p;
  }

  function renderRangeControl() {
    var wrap = byId('rangeControl');
    var r = computeRange(state.range);
    wrap.innerHTML = '<button class="btn range-btn" id="rangeBtn" aria-haspopup="true" aria-expanded="false">' + icon('calendar', 'sm') + '<span>' + esc(r.label) + '</span>' + icon('chevronDown', 'sm') + '</button>';
    var btn = wrap.querySelector('#rangeBtn');
    btn.addEventListener('click', function (e) {
      e.stopPropagation();
      var open = wrap.querySelector('.range-menu');
      if (open) { open.remove(); btn.setAttribute('aria-expanded', 'false'); return; }
      btn.setAttribute('aria-expanded', 'true');
      var menu = document.createElement('div');
      menu.className = 'range-menu';
      menu.setAttribute('role', 'menu');
      var today = startOfDay(new Date());
      var cf = state.range.id === 'custom' ? state.range.from : isoDate(addDays(today, -29));
      var ct = state.range.id === 'custom' ? state.range.to : isoDate(today);
      menu.innerHTML = PRESETS.map(function (p) {
        return '<button class="opt" role="menuitemradio" aria-checked="' + (state.range.id === p.id) + '" data-id="' + p.id + '">' + esc(p.label) + (state.range.id === p.id ? icon('check', 'sm') : '') + '</button>';
      }).join('') + '<div class="range-custom"><label>From<input type="date" id="rcFrom" value="' + cf + '" max="' + isoDate(today) + '"></label><label>To<input type="date" id="rcTo" value="' + ct + '" max="' + isoDate(today) + '"></label><button class="btn sm primary" id="rcApply">Apply custom range</button></div>';
      wrap.appendChild(menu);
      menu.addEventListener('click', function (ev) { ev.stopPropagation(); });
      menu.querySelectorAll('button.opt').forEach(function (b) {
        b.addEventListener('click', function () { setRange({ id: b.getAttribute('data-id') }); });
      });
      menu.querySelector('#rcApply').addEventListener('click', function () {
        var f = menu.querySelector('#rcFrom').value, t = menu.querySelector('#rcTo').value;
        if (!parseDate(f) || !parseDate(t) || parseDate(t) < parseDate(f)) { toast('Choose a valid date range', true); return; }
        setRange({ id: 'custom', from: f, to: t });
      });
    });
  }
  document.addEventListener('click', function () { var m = document.querySelector('.range-menu'); if (m) m.remove(); });
  document.addEventListener('keydown', function (e) { if (e.key === 'Escape') { var m = document.querySelector('.range-menu'); if (m) m.remove(); closeDrawer(); } });

  function setRange(r) {
    state.range = r;
    lsSet('range', JSON.stringify(r));
    renderRangeControl();
    route();
  }

  // ------------------------------------------------------------------ building blocks
  var uid = 0;
  function nid() { return 'x' + (++uid); }

  function card(o) {
    return '<section class="card ' + (o.cls || '') + '"' + (o.id ? ' id="' + o.id + '"' : '') + '>' +
      (o.title ? '<div class="card-head"><div><h2>' + esc(o.title) + '</h2>' + (o.hint ? '<div class="hint">' + o.hint + '</div>' : '') + '</div>' + (o.tools ? '<div class="tools">' + o.tools + '</div>' : '') + '</div>' : '') +
      '<div class="card-body"' + (o.body ? '' : '') + (o.bodyId ? ' id="' + o.bodyId + '"' : '') + '>' + (o.body || skeleton(o.h || 160)) + '</div></section>';
  }
  function skeleton(h) { return '<div class="skeleton" style="height:' + h + 'px"></div>'; }
  function empty(title, text, ic) { return '<div class="empty">' + icon(ic || 'chart') + '<strong>' + esc(title) + '</strong><span class="small">' + esc(text || '') + '</span></div>'; }
  function errorHtml(e) {
    if (e && (e.status === 401 || e.status === 403)) return empty(e.status === 401 ? 'Sign-in required' : 'Administrator access required', e.status === 401 ? 'Open MediaStats from the server dashboard while signed in as an administrator.' : 'MediaStats analytics are only available to server administrators.', 'alert');
    return '<div class="error-box">' + icon('alert', 'sm') + ' ' + esc((e && e.message) || 'Something went wrong') + '</div>';
  }
  function fill(id, html) { var n = byId(id); if (n) n.innerHTML = html; return n; }
  function seg(id, options, current) {
    return '<div class="seg" role="group" id="' + id + '">' + options.map(function (o) {
      return '<button type="button" data-v="' + esc(o[0]) + '" aria-pressed="' + (o[0] === current) + '">' + esc(o[1]) + '</button>';
    }).join('') + '</div>';
  }
  function onSeg(id, cb) {
    var g = byId(id);
    if (!g) return;
    g.addEventListener('click', function (e) {
      var b = e.target.closest('button');
      if (!b) return;
      g.querySelectorAll('button').forEach(function (x) { x.setAttribute('aria-pressed', x === b ? 'true' : 'false'); });
      cb(b.getAttribute('data-v'));
    });
  }
  function delta(cur, prev, invert) {
    if (prev == null) return '';
    if (!prev && !cur) return '<span class="delta flat">No change</span>';
    if (!prev) return '<span class="delta up">' + icon('up') + 'New</span>';
    var pct = ((cur - prev) / prev) * 100;
    if (Math.abs(pct) < 0.5) return '<span class="delta flat">±0%</span>';
    var up = pct > 0;
    var good = invert ? !up : up;
    return '<span class="delta ' + (good ? 'up' : 'down') + '" title="Compared with the previous ' + esc(computeRange(state.range).label.toLowerCase()) + ' period">' + icon(up ? 'up' : 'down') + (up ? '+' : '') + Math.round(pct) + '%</span>';
  }
  function kpi(label, ic, value, foot) {
    return '<div class="card kpi"><div class="label">' + icon(ic, 'sm') + esc(label) + '</div><div class="value">' + value + '</div><div class="foot">' + (foot || '') + '</div></div>';
  }
  function durValue(sec) {
    var s = fmtDur(sec);
    return esc(s).replace(/(\d)([dhms])\b/g, '$1<small>$2</small>');
  }
  function legend(items) {
    return '<div class="legend">' + items.map(function (i) {
      return '<span><i class="' + (i.dashed ? 'dash' : i.line ? 'line' : '') + '" style="background:' + i.color + '"></i>' + esc(i.label) + (i.value != null ? ' <b>' + esc(i.value) + '</b>' : '') + '</span>';
    }).join('') + '</div>';
  }

  function rankList(rows, valueFn, subFn, opts) {
    opts = opts || {};
    if (!rows || !rows.length) return empty('Nothing here yet', opts.emptyText || 'No playback recorded for this period.');
    var max = Math.max.apply(null, rows.map(valueFn).concat([1]));
    return '<div class="rank-list">' + rows.map(function (r, i) {
      var tt = opts.noImage ? { t: r.name, s: '' } : itemTitle(r);
      var v = valueFn(r);
      return '<button class="rank-item' + (opts.noImage ? ' noimg' : '') + '" data-id="' + esc(r.id || '') + '" data-name="' + esc(r.name || '') + '">' +
        '<span class="rk">' + (i + 1) + '</span>' + (opts.noImage ? '' : posterFor(r)) +
        '<span style="min-width:0"><div class="t">' + esc(tt.t) + '</div><div class="s">' + esc(subFn ? (r.type === 'Episode' && !opts.noImage ? tt.s + ' · ' : '') + subFn(r) : tt.s) + '</div><div class="meter"><i style="width:' + ((v / max) * 100).toFixed(1) + '%;background:' + (opts.color || 'var(--s1)') + '"></i></div></span>' +
        '<span class="v">' + esc(opts.fmt ? opts.fmt(v, r) : fmtNum(v)) + (opts.unit ? '<div class="s">' + esc(opts.unit(r)) + '</div>' : '') + '</span></button>';
    }).join('') + '</div>';
  }

  function posterRow(rows, subFn) {
    if (!rows || !rows.length) return empty('Nothing here yet', 'No items to show.');
    return '<div class="poster-row">' + rows.map(function (r) {
      var tt = itemTitle(r);
      return '<button class="poster-card" data-id="' + esc(r.id || '') + '" title="' + esc(tt.t) + '">' + posterFor(r) + '<div class="t">' + esc(tt.t) + '</div><div class="s">' + esc(subFn ? subFn(r) : tt.s) + '</div></button>';
    }).join('') + '</div>';
  }

  function collectionNotice(data) {
    if (!data) return '';
    var r = computeRange(state.range);
    var since = data.collectionStartedAt;
    if (!since) return '';
    var parts = [];
    if (r.from < since) parts.push('MediaStats began collecting playback on <b>' + esc(fmtDate(since)) + '</b>; earlier dates in this range have no playback data.');
    if (data.sessionsPurgedBefore && r.from < data.sessionsPurgedBefore) parts.push('Detailed history before ' + esc(fmtDate(data.sessionsPurgedBefore)) + ' was removed by your retention setting; totals for that period come from long-term aggregates.');
    return parts.length ? '<div class="notice">' + icon('info', 'sm') + '<div>' + parts.join(' ') + '</div></div>' : '';
  }

  /** Shown until the first playback has been recorded, e.g. on a brand-new server. */
  function gettingStarted() {
    var st = state.status;
    if (!st || (st.counts && st.counts.sessions > 0)) return '';
    var lib = st.counts && st.counts.libraryItems > 0
      ? fmtNum(st.counts.libraryItems) + ' library items are indexed.'
      : 'Your library has not been indexed yet (it is indexed automatically, or use <a href="#" data-go="settings">Settings → Scan library now</a>).';
    return '<div class="notice">' + icon('info', 'sm') + '<div><b>MediaStats is running and waiting for the first playback.</b> It records playback from ' + esc(fmtDate(st.data && st.data.collectionStartedAt)) +
      ' onwards — play something on any client and it appears here within a minute. ' + lib + ' Statistics fill in as your server is used.</div></div>';
  }

  // ------------------------------------------------------------------ drawer
  function openDrawer(title, html) {
    byId('ms-drawerTitle').textContent = title;
    byId('ms-drawerBody').innerHTML = html;
    var d = byId('ms-drawer');
    d.hidden = false;
    byId('ms-drawerClose').focus();
  }
  function closeDrawer() { var d = byId('ms-drawer'); if (d && !d.hidden) d.hidden = true; C.hideTip(); }

  function showItem(id) {
    if (!id) return;
    openDrawer('Loading…', skeleton(200));
    api('item', rangeParams({ itemId: id })).then(function (d) {
      var it = d.item, tt = itemTitle(it), s = d.summary || {};
      byId('ms-drawerTitle').textContent = tt.t;
      var html = '<div style="display:grid;grid-template-columns:110px 1fr;gap:16px;align-items:start">' + posterFor(it) +
        '<div><div class="muted small">' + esc(typeLabel(it.type)) + (it.year ? ' · ' + it.year : '') + (it.runtimeTicks ? ' · ' + fmtTicks(it.runtimeTicks) : '') + '</div><div style="font-weight:600;margin:4px 0 10px">' + esc(tt.s) + '</div>' +
        '<dl class="kv"><dt>Plays</dt><dd>' + fmtNum(s.plays) + '</dd><dt>Unique viewers</dt><dd>' + fmtNum(s.viewers) + '</dd><dt>Watch time</dt><dd>' + fmtDur(s.seconds) + '</dd><dt>Completed</dt><dd>' + fmtNum(s.completed) + '</dd><dt>First played</dt><dd>' + fmtDate(s.firstPlayed) + '</dd><dt>Last played</dt><dd>' + fmtRel(s.lastPlayed) + '</dd></dl></div></div>';
      if (d.genres && d.genres.length) html += '<div><div class="section-title">Genres</div><div class="chips" style="margin-top:10px">' + d.genres.map(function (g) { return '<span class="chip">' + esc(g) + '</span>'; }).join('') + '</div></div>';
      html += '<div><div class="section-title">Who watched (selected period)</div><div style="margin-top:8px">' + (d.viewers.length ? '<table class="data"><thead><tr><th>User</th><th class="n">Plays</th><th class="n">Watched</th><th class="n">Last</th></tr></thead><tbody>' + d.viewers.map(function (v) {
        return '<tr class="click" data-user="' + esc(v.userId) + '"><td>' + esc(v.userName || 'Unknown') + '</td><td class="n">' + fmtNum(v.plays) + '</td><td class="n">' + fmtDur(v.seconds) + '</td><td class="n">' + fmtRel(v.lastPlayed) + '</td></tr>';
      }).join('') + '</tbody></table>' : empty('No viewers', 'Nobody watched this in the selected period.')) + '</div></div>';
      var people = (d.people || []).filter(function (p) { return p.role === 'Director'; }).map(function (p) { return p.name; });
      if (people.length) html += '<div class="muted small">Directed by ' + esc(people.join(', ')) + '</div>';
      byId('ms-drawerBody').innerHTML = html;
      document.querySelectorAll('#ms-drawerBody tr[data-user]').forEach(function (tr) { tr.addEventListener('click', function () { closeDrawer(); navigate('users/' + tr.getAttribute('data-user')); }); });
    }).catch(function (e) { byId('ms-drawerBody').innerHTML = errorHtml(e); });
  }

  function showSession(id) {
    openDrawer('Playback session', skeleton(200));
    api('session', { id: id }).then(function (s) {
      var title = s.itemType === 'Episode' && s.seriesName ? s.seriesName + ' – ' + (s.itemName || '') : s.itemName || 'Unknown item';
      byId('ms-drawerTitle').textContent = title;
      var rows = [
        ['User', s.userName], ['Started', fmtDateTime(+s.startedAt)], ['Ended', s.endedAt ? fmtDateTime(+s.endedAt) : 'In progress'],
        ['Watched', fmtDur(+s.playSeconds)], ['Paused', fmtDur(+s.pausedSeconds)], ['Progress', s.progressPct ? fmtPct(+s.progressPct) : '–'],
        ['Completed', s.completed === '1' ? 'Yes' : 'No'], ['End reason', humanize(s.endReason || s.state)], ['Pauses / seeks', (s.pauseCount || 0) + ' / ' + (s.seekCount || 0)],
        ['Client', [s.client, s.appVersion].filter(Boolean).join(' ')], ['Device', s.deviceName], ['Play method', METHOD_LABELS[s.playMethod] || s.playMethod || 'Unknown'],
        ['Source', [s.sourceVideoCodec, s.sourceHeight ? s.sourceHeight + 'p' : null, s.videoRange, s.sourceAudioCodec].filter(Boolean).join(' · ')],
        ['Source bitrate', s.sourceBitrate ? (s.sourceBitrate / 1e6).toFixed(1) + ' Mbps' : null],
      ];
      if (s.isTranscode === '1') {
        rows.push(['Transcoded to', [s.transcodeVideoCodec, s.transcodeHeight ? s.transcodeHeight + 'p' : null, s.transcodeAudioCodec, s.transcodeContainer].filter(Boolean).join(' · ')]);
        rows.push(['Video / audio', (s.videoDirect === '1' ? 'Direct' : 'Transcoded') + ' / ' + (s.audioDirect === '1' ? 'Direct' : 'Transcoded')]);
        rows.push(['Reasons', (s.transcodeReasons || '').split(',').filter(Boolean).map(humanize).join(', ')]);
        rows.push(['Hardware acceleration', s.hwAccel || 'None reported']);
      }
      byId('ms-drawerBody').innerHTML = '<dl class="kv">' + rows.filter(function (r) { return r[1]; }).map(function (r) { return '<dt>' + esc(r[0]) + '</dt><dd>' + esc(r[1]) + '</dd>'; }).join('') + '</dl>' +
        '<div class="actions"><button class="btn sm" id="dItem">' + icon('film', 'sm') + 'Title statistics</button><a class="btn sm" href="#" data-go="users/' + esc(s.userId) + '">' + icon('user', 'sm') + 'User statistics</a></div>';
      byId('dItem').addEventListener('click', function () { showItem(s.seriesId || s.itemId); });
      document.querySelector('#ms-drawerBody a').addEventListener('click', closeDrawer);
    }).catch(function (e) { byId('ms-drawerBody').innerHTML = errorHtml(e); });
  }

  // Delegated clicks for content lists.
  document.addEventListener('click', function (e) {
    var b = e.target.closest('.rank-item[data-id], .poster-card[data-id], .kpi-link[data-id]');
    if (b && b.closest('.ms-root') && b.getAttribute('data-id') && !b.closest('[data-noclick]')) showItem(b.getAttribute('data-id'));
  });

  // ------------------------------------------------------------------ pages
  var PAGES = [
    { id: 'overview', label: 'Overview', icon: 'overview', render: pageOverview },
    { id: 'users', label: 'Users', icon: 'users', render: pageUsers },
    { id: 'library', label: 'Library', icon: 'library', render: pageLibrary },
    { id: 'missing', label: 'Missing', icon: 'missing', render: pageMissing },
    { id: 'playback', label: 'Playback', icon: 'playback', render: pagePlayback },
    { id: 'popularity', label: 'Popularity', icon: 'flame', render: pagePopularity },
    { id: 'activity', label: 'Activity', icon: 'activity', render: pageActivity },
    { sep: true },
    { id: 'export', label: 'Export', icon: 'download', render: pageExport },
    { id: 'settings', label: 'Settings', icon: 'settings', render: pageSettings },
  ];

  var navToken = 0;
  var pageTimers = [];
  function clearTimers() { pageTimers.forEach(clearInterval); pageTimers = []; }

  function navigate(path) {
    state.path = path;
    try { sessionStorage.setItem('mediastats.path', path); } catch (e) { /* ignore */ }
    route();
    if (state.rootEl && state.rootEl.getBoundingClientRect().top < 0) state.rootEl.scrollIntoView({ block: 'start' });
  }

  function route() {
    if (!state.rootEl) return;
    clearTimers();
    closeDrawer();
    var parts = (state.path || 'overview').split('/');
    var page = PAGES.filter(function (p) { return p.id === parts[0]; })[0] || PAGES[0];
    state.rootEl.querySelectorAll('#nav a').forEach(function (a) { if (a.getAttribute('data-id') === page.id) a.setAttribute('aria-current', 'page'); else a.removeAttribute('aria-current'); });
    byId('pageTitle').textContent = page.label;
    byId('pageSubtitle').textContent = '';
    byId('rangeControl').style.visibility = page.id === 'settings' ? 'hidden' : '';
    var content = byId('content');
    content.innerHTML = '';
    var tok = ++navToken;
    try {
      page.render(content, parts.slice(1), function () { return tok === navToken && !!state.rootEl; });
    } catch (e) {
      content.innerHTML = errorHtml(e);
    }
  }
  function subtitle(text) { byId('pageSubtitle').textContent = text; }

  /** Runs an API call and renders into a slot, ignoring results that arrive after navigation. */
  function load(alive, promise, render, slotId) {
    return promise.then(function (d) { if (alive()) render(d); }).catch(function (e) { if (alive()) { if (slotId) fill(slotId, errorHtml(e)); else byId('content').innerHTML = errorHtml(e); } });
  }

  // ---------------------------------------------------------------- Overview
  function pageOverview(root, _, alive) {
    var r = computeRange(state.range);
    subtitle(r.label + (state.status ? ' · ' + (state.status.serverName || state.status.platform) : ''));
    var ids = { live: nid(), kpis: nid(), series: nid(), heat: nid(), hours: nid(), days: nid(), types: nid(), genres: nid(), top: nid(), note: nid() };
    root.innerHTML = '<div id="' + ids.note + '"></div><div id="' + ids.live + '"></div>' +
      '<div class="grid g-kpi" id="' + ids.kpis + '">' + [1, 2, 3, 4, 5, 6, 7, 8].map(function () { return '<div class="card kpi">' + skeleton(64) + '</div>'; }).join('') + '</div>' +
      card({ title: 'Viewing activity', hint: 'Compared with the previous period of equal length', tools: seg('actMetric', [['plays', 'Plays'], ['hours', 'Hours watched']], lsGet('actMetric') || 'hours') + '<label class="check small"><input type="checkbox" id="actCompare"' + (lsGet('actCompare') === '0' ? '' : ' checked') + '> Compare</label>', bodyId: ids.series, h: 260 }) +
      '<div class="grid g-21">' + card({ title: 'When people watch', hint: 'Plays by weekday and hour, in your local time', bodyId: ids.heat, h: 220 }) +
      '<section class="card"><div class="card-head"><div><h2>By hour of day</h2></div></div><div id="' + ids.hours + '">' + skeleton(120) + '</div><div class="card-head" style="margin:18px 0 10px"><div><h2>By day of week</h2></div></div><div id="' + ids.days + '">' + skeleton(120) + '</div></section></div>' +
      '<div class="grid g-2">' + card({ title: 'Content breakdown', hint: 'Share of watch time by media type', bodyId: ids.types, h: 180 }) + card({ title: 'Most watched genres', hint: 'By watch time', bodyId: ids.genres, h: 180 }) + '</div>' +
      card({ title: 'Most popular content', hint: 'Ranked by plays · unique viewers shown beneath', tools: seg('topKind', [['movies', 'Movies'], ['series', 'TV shows'], ['episodes', 'Episodes'], ['music', 'Music']], 'movies'), bodyId: ids.top, h: 220 });

    var p = rangeParams();
    load(alive, api('overview', p), function (d) {
      var c = d.current, pv = d.previous;
      fill(ids.note, gettingStarted() || collectionNotice(d.data));
      var top = d.topTitle;
      var html = [
        kpi('Total plays', 'play', fmtNum(c.plays), delta(c.plays, pv && pv.plays)),
        kpi('Watch time', 'clock', durValue(c.watchSeconds), delta(c.watchSeconds, pv && pv.watchSeconds)),
        kpi('Active users', 'users', fmtNum(c.activeUsers), delta(c.activeUsers, pv && pv.activeUsers)),
        kpi('Movies watched', 'film', fmtNum(c.moviesWatched), '<span>' + fmtNum(c.moviePlays) + ' plays</span>' + delta(c.moviesWatched, pv && pv.moviesWatched)),
        kpi('Episodes watched', 'tv', fmtNum(c.episodesWatched), '<span>' + fmtNum(c.episodePlays) + ' plays</span>' + delta(c.episodesWatched, pv && pv.episodesWatched)),
        kpi('Avg. session', 'activity', durValue(c.avgSessionSeconds), delta(c.avgSessionSeconds, pv && pv.avgSessionSeconds)),
        top ? '<button class="card kpi feature kpi-link" data-id="' + esc(top.id) + '" style="text-align:left">' + posterFor(top) + '<div style="min-width:0"><div class="label">' + icon('trophy', 'sm') + 'Most popular</div><div class="value">' + esc(itemTitle(top).t) + '</div><div class="foot">' + fmtNum(top.plays) + ' plays · ' + fmtNum(top.viewers) + ' viewer' + (top.viewers === 1 ? '' : 's') + '</div></div></button>'
          : kpi('Most popular', 'trophy', '<span class="muted" style="font-size:15px">No plays yet</span>', ''),
        kpi('Avg. daily watch time', 'calendar', durValue(c.avgDailySeconds), delta(c.avgDailySeconds, pv && pv.avgDailySeconds) + (c.days ? '<span class="faint">over ' + fmtNum(c.days) + ' day' + (c.days === 1 ? '' : 's') + '</span>' : '')),
      ];
      fill(ids.kpis, html.join(''));
    });

    loadLive(alive, ids.live, true);

    var seriesData = null;
    function drawSeries() {
      if (!seriesData) return;
      var metric = lsGet('actMetric') || 'hours', compare = lsGet('actCompare') !== '0';
      var cur = seriesData.current, prev = seriesData.previous, b = seriesData.bucket;
      var val = function (pt) { return metric === 'plays' ? pt.plays : pt.seconds; };
      var fmt = metric === 'plays' ? fmtNum : fmtHours;
      var node = fill(ids.series, '<div class="chart" id="' + ids.series + 'c"></div><div id="' + ids.series + 'l"></div>');
      if (!node) return;
      var total = cur.reduce(function (a, pt) { return a + val(pt); }, 0);
      if (!total && !(prev || []).some(function (pt) { return val(pt) > 0; })) { node.innerHTML = empty('No playback in this period', 'Activity appears here as soon as someone watches something.'); return; }
      var series = [{ name: 'This period', color: 'var(--s1)', values: cur.map(val), area: true, tipName: function (i) { return fmtBucket(cur[i].t, b); } }];
      if (compare && prev && prev.length) {
        series.push({ name: 'Previous period', color: 'var(--prev)', dashed: true, values: cur.map(function (_, i) { return prev[i] ? val(prev[i]) : null; }), tipName: function (i) { return prev[i] ? fmtBucket(prev[i].t, b) : 'Previous'; } });
      }
      C.line(byId(ids.series + 'c'), {
        labels: cur.map(function (pt) { return pt.t; }), series: series, fmt: fmt, fmtAxis: metric === 'plays' ? fmtCompact : fmtHoursAxis,
        xLabel: function (i) { return fmtBucket(cur[i].t, b); }, tipTitle: function (i) { return fmtBucketLong(cur[i].t, b); }, height: 250, aria: 'Viewing activity over time',
      });
      var items = [{ label: 'This period', color: 'var(--s1)', line: true, value: fmt(total) }];
      if (series.length > 1) items.push({ label: 'Previous period', color: 'var(--prev)', dashed: true, value: fmt(prev.reduce(function (a, pt) { return a + val(pt); }, 0)) });
      fill(ids.series + 'l', legend(items));
    }
    load(alive, api('series', p), function (d) { seriesData = d; drawSeries(); }, ids.series);
    onSeg('actMetric', function (v) { lsSet('actMetric', v); drawSeries(); });
    byId('actCompare').addEventListener('change', function (e) { lsSet('actCompare', e.target.checked ? '1' : '0'); drawSeries(); });

    load(alive, api('patterns', p), function (d) { drawPatterns(d, ids); }, ids.heat);

    load(alive, api('types', p), function (rows) { drawTypes(ids.types, rows); }, ids.types);
    load(alive, api('top', rangeParams({ kind: 'genres', metric: 'watch', limit: 10 })), function (rows) {
      var n = fill(ids.genres, '<div></div>');
      if (!rows.length) { n.innerHTML = empty('No genres yet', 'Genres come from the metadata of played items.'); return; }
      C.hbars(n.firstChild, rows.map(function (g) { return { label: g.name, value: g.seconds, display: fmtHours(g.seconds), sub: fmtNum(g.plays) + ' plays' }; }), { color: 'var(--s1)' });
    }, ids.genres);

    function drawTop(kind) {
      fill(ids.top, skeleton(220));
      load(alive, api('top', rangeParams({ kind: kind, metric: 'plays', limit: 10 })), function (rows) {
        fill(ids.top, rows.length ? posterRow(rows.map(function (r, i) { r._rank = i + 1; return r; }), function (r) { return '#' + r._rank + ' · ' + fmtNum(r.plays) + ' plays · ' + fmtNum(r.viewers) + ' viewer' + (r.viewers === 1 ? '' : 's'); }) : empty('Nothing played yet', 'Top content appears once playback has been recorded for this period.', kind === 'music' ? 'music' : 'film'));
      }, ids.top);
    }
    drawTop('movies');
    onSeg('topKind', drawTop);
  }

  function drawPatterns(d, ids) {
    var metricPlays = true;
    var heat = d.heatmap.map(function (row) { return row.map(function (c) { return metricPlays ? c[0] : c[1]; }); });
    var total = heat.reduce(function (a, r) { return a + r.reduce(function (x, y) { return x + y; }, 0); }, 0);
    if (!total) {
      fill(ids.heat, empty('No playback in this period', 'The heatmap fills in as viewing is recorded.'));
      fill(ids.hours, '<div class="faint small">No data</div>');
      fill(ids.days, '<div class="faint small">No data</div>');
      return;
    }
    C.heatmap(fill(ids.heat, '<div></div>').firstChild, heat, {
      order: WEEK_ORDER, dayLabel: function (x) { return DAYS[x]; }, hourLabel: hourLabel, aria: 'Plays by weekday and hour',
      tip: function (day, h) { var c = d.heatmap[day][h]; return '<div class="tt-h">' + DAYS[day] + ' · ' + hourLabel(h) + '–' + hourLabel((h + 1) % 24) + '</div>' + C.row(null, 'Plays', fmtNum(c[0])) + C.row(null, 'Watched', fmtHours(c[1])); },
    });
    var peakH = d.hours.reduce(function (a, b) { return b.plays > a.plays ? b : a; });
    C.bars(fill(ids.hours, '<div class="chart"></div>').firstChild, {
      labels: d.hours.map(function (h) { return hourLabel(h.hour); }), values: d.hours.map(function (h) { return h.plays; }), height: 130,
      color: function (i) { return i === peakH.hour ? 'var(--s1)' : 'color-mix(in srgb, var(--s1) 55%, var(--surface))'; },
      fmt: fmtNum, fmtAxis: fmtCompact, xLabel: function (i) { return i % 6 === 0 ? hourLabel(i) : ''; }, aria: 'Plays by hour of day',
      tip: function (i) { var h = d.hours[i]; return '<div class="tt-h">' + hourLabel(h.hour) + '–' + hourLabel((h.hour + 1) % 24) + '</div>' + C.row('var(--s1)', 'Plays', fmtNum(h.plays)) + C.row(null, 'Watched', fmtHours(h.seconds)); },
    });
    var days = WEEK_ORDER.map(function (x) { return d.days[x]; });
    var peakD = days.reduce(function (a, b) { return b.plays > a.plays ? b : a; });
    C.bars(fill(ids.days, '<div class="chart"></div>').firstChild, {
      labels: days.map(function (x) { return DAYS[x.day]; }), values: days.map(function (x) { return x.plays; }), height: 130,
      color: function (i) { return days[i] === peakD ? 'var(--s1)' : 'color-mix(in srgb, var(--s1) 55%, var(--surface))'; },
      fmt: fmtNum, fmtAxis: fmtCompact, aria: 'Plays by day of week',
      tip: function (i) { var x = days[i]; return '<div class="tt-h">' + DAYS[x.day] + '</div>' + C.row('var(--s1)', 'Plays', fmtNum(x.plays)) + C.row(null, 'Watched', fmtHours(x.seconds)); },
    });
  }

  function drawTypes(id, rows) {
    var n = fill(id, '<div></div><div class="table-wrap" style="margin-top:14px"></div>');
    if (!rows.length) { n.innerHTML = empty('No playback in this period', ''); return; }
    C.share(n.firstChild, rows.map(function (r) { return { label: typeLabel(r.type), value: r.seconds, color: typeColor(r.type), display: fmtHours(r.seconds) }; }), { aria: 'Watch time by media type' });
    n.lastChild.innerHTML = '<table class="data"><thead><tr><th>Type</th><th class="n">Plays</th><th class="n">Titles</th><th class="n">Watched</th></tr></thead><tbody>' + rows.map(function (r) {
      return '<tr><td>' + esc(typeLabel(r.type)) + '</td><td class="n">' + fmtNum(r.plays) + '</td><td class="n">' + fmtNum(r.titles) + '</td><td class="n">' + fmtDur(r.seconds) + '</td></tr>';
    }).join('') + '</tbody></table>';
  }

  // ---------------------------------------------------------------- live sessions (shared)
  function loadLive(alive, slot, compact) {
    function draw() {
      api('live').then(function (rows) {
        if (!alive()) return;
        if (!rows.length) { fill(slot, compact ? '' : card({ title: 'Now playing', body: empty('Nothing is playing right now', 'Active sessions appear here in real time.', 'playback') })); updateFoot(0); return; }
        updateFoot(rows.length);
        fill(slot, card({ title: 'Now playing', hint: rows.length + ' active session' + (rows.length === 1 ? '' : 's') + ' · refreshes every 10 seconds', body: '<div class="live-grid">' + rows.map(liveCard).join('') + '</div>' }));
      }).catch(function (e) { if (alive() && !compact) fill(slot, card({ title: 'Now playing', body: errorHtml(e) })); });
    }
    draw();
    pageTimers.push(setInterval(function () { if (alive() && !document.hidden) draw(); }, 10000));
  }
  function liveCard(s) {
    var tt = itemTitle({ type: s.itemType, name: s.itemName, seriesName: s.seriesName, season: s.season, episode: s.episode });
    var pct = s.runtimeTicks ? Math.min(100, (s.positionTicks || 0) / s.runtimeTicks * 100) : 0;
    var method = s.playMethod || 'Unknown';
    var tc = s.transcode;
    var tcText = method === 'Transcode' && tc ? (tc.isVideoDirect ? 'Audio transcode' : 'Video → ' + [tc.videoCodec, tc.height ? tc.height + 'p' : null].filter(Boolean).join(' ')) + (tc.hardwareAcceleration ? ' (' + tc.hardwareAcceleration + ')' : '') : null;
    return '<div class="live">' + posterFor({ id: s.itemId, seriesId: s.seriesId, type: s.itemType }) + '<div style="min-width:0">' +
      '<div class="t">' + esc(tt.t) + '</div><div class="s">' + esc(tt.s) + '</div>' +
      '<div class="s" style="margin-top:3px">' + icon('user', 'sm') + ' ' + esc(s.userName || 'Unknown') + ' · ' + esc([s.client, s.device].filter(Boolean).join(' on ')) + '</div>' +
      '<div class="meta"><span class="badge ' + (method === 'Transcode' ? 'transcode' : 'direct') + '"><i style="background:' + (METHOD_COLORS[method] || 'var(--prev)') + '"></i>' + esc(METHOD_LABELS[method] || method) + '</span>' +
      (s.isPaused ? '<span class="badge">' + icon('pause', 'sm') + 'Paused</span>' : '') +
      (s.sourceHeight ? '<span class="badge">' + esc(s.sourceHeight >= 1800 ? '4K' : s.sourceHeight + 'p') + (s.videoRange && s.videoRange !== 'SDR' ? ' ' + esc(s.videoRange) : '') + '</span>' : '') +
      (tcText ? '<span class="badge">' + esc(tcText) + '</span>' : '') + '</div></div>' +
      // Full card width, below the poster and details.
      '<div class="live-progress"><div class="progress"><i style="width:' + pct.toFixed(1) + '%"></i></div><div class="progress-label"><span>' + fmtTicks(s.positionTicks) + ' / ' + fmtTicks(s.runtimeTicks) + '</span><span>' + (s.startedAt ? 'Started ' + fmtTime(s.startedAt) : '') + '</span></div></div>' +
      '</div>';
  }
  function updateFoot(n) {
    var pill = byId('livePill');
    if (pill) pill.innerHTML = n ? '<span class="live-dot"></span>' + n + ' playing now' : '';
    var f = byId('msFoot');
    if (f && state.status) f.textContent = 'MediaStats ' + state.status.version + ' · ' + state.status.platform + ' ' + (state.status.serverVersion || '');
  }

  // ---------------------------------------------------------------- Users
  var LB_METRICS = [['watch', 'Watch time'], ['plays', 'Plays'], ['movies', 'Movies'], ['tv', 'TV'], ['music', 'Music'], ['avgSession', 'Longest sessions'], ['recent', 'Active recently'], ['completion', 'Completion rate'], ['activeDays', 'Active days']];
  function lbFmt(metric, v) { return metric === 'plays' || metric === 'activeDays' ? fmtNum(v) : metric === 'completion' ? fmtPct(v, 0) : metric === 'avgSession' ? fmtDur(v) : fmtHours(v); }

  function pageUsers(root, args, alive) {
    if (args[0]) return pageUser(root, decodeURIComponent(args[0]), alive);
    subtitle(computeRange(state.range).label);
    var ids = { lb: nid(), list: nid() };
    var metric = lsGet('lbMetric') || 'watch';
    root.innerHTML = '<div class="grid g-21">' + card({ title: 'All users', hint: 'Select a user for detailed analytics', bodyId: ids.list, h: 300 }) +
      card({ title: 'Leaderboard', tools: '<select id="lbMetric" aria-label="Leaderboard metric">' + LB_METRICS.map(function (m) { return '<option value="' + m[0] + '"' + (m[0] === metric ? ' selected' : '') + '>' + esc(m[1]) + '</option>'; }).join('') + '</select>', bodyId: ids.lb, h: 300 }) + '</div>';

    function drawLb() {
      fill(ids.lb, skeleton(260));
      load(alive, api('leaderboard', rangeParams({ metric: metric, limit: 15 })), function (rows) {
        if (!rows.length) { fill(ids.lb, empty('No activity yet', 'Rankings appear once users have watched something in this period.', 'trophy')); return; }
        var max = rows[0].value || 1;
        fill(ids.lb, '<div class="rank-list" data-noclick>' + rows.map(function (u) {
          return '<a class="rank-item" href="#" data-go="users/' + esc(u.userId) + '" style="text-decoration:none"><span class="rk">' + u.rank + '</span>' + avatar({ id: u.userId, name: u.name, hasImage: u.hasImage, imageTag: u.imageTag }) +
            '<span style="min-width:0"><div class="t">' + esc(u.name) + '</div><div class="meter"><i style="width:' + (u.value / max * 100).toFixed(1) + '%"></i></div></span><span class="v">' + esc(lbFmt(metric, u.value)) + '</span></a>';
        }).join('') + '</div>');
      }, ids.lb);
    }
    drawLb();
    byId('lbMetric').addEventListener('change', function (e) { metric = e.target.value; lsSet('lbMetric', metric); drawLb(); });

    load(alive, api('users', rangeParams()), function (users) {
      var sort = { key: 'watchSeconds', dir: -1 };
      var cols = [
        ['name', 'User', false], ['lastActive', 'Last active', true], ['plays', 'Plays', true], ['watchSeconds', 'Watch time', true], ['avgSessionSeconds', 'Avg. session', true], ['favouriteType', 'Favourite type', false, 'hide-sm'], ['topGenre', 'Top genre', false, 'hide-sm'],
      ];
      function draw() {
        var rows = users.slice().sort(function (a, b) {
          var x = a[sort.key], y = b[sort.key];
          if (typeof x === 'string' || typeof y === 'string') return sort.dir * String(x || '').localeCompare(String(y || ''));
          return sort.dir * ((x || 0) - (y || 0));
        });
        fill(ids.list, '<div class="table-wrap"><table class="data"><thead><tr>' + cols.map(function (c) {
          var s = sort.key === c[0] ? (sort.dir > 0 ? 'ascending' : 'descending') : null;
          return '<th class="' + (c[2] ? 'n ' : '') + (c[3] || '') + '"' + (s ? ' aria-sort="' + s + '"' : '') + '><button class="sort" data-k="' + c[0] + '">' + esc(c[1]) + (s ? icon(sort.dir > 0 ? 'up' : 'down', 'sm') : '') + '</button></th>';
        }).join('') + '</tr></thead><tbody>' + rows.map(function (u) {
          return '<tr class="click" data-id="' + esc(u.id) + '"><td><div class="who">' + avatar(u) + '<div style="min-width:0"><div class="t">' + esc(u.name || 'Unknown') + '</div>' + (!u.onServer ? '<div class="faint small">Removed from server</div>' : u.isDisabled ? '<div class="faint small">Disabled</div>' : '') + '</div></div></td>' +
            '<td class="n">' + esc(fmtRel(u.lastActive)) + '</td><td class="n">' + fmtNum(u.plays) + '</td><td class="n">' + fmtDur(u.watchSeconds) + '</td><td class="n">' + (u.plays ? fmtDur(u.avgSessionSeconds) : '–') + '</td>' +
            '<td class="hide-sm">' + esc(u.favouriteType ? typeLabel(u.favouriteType) : '–') + '</td><td class="hide-sm">' + esc(u.topGenre || '–') + '</td></tr>';
        }).join('') + '</tbody></table></div>');
        document.querySelectorAll('#' + ids.list + ' tr[data-id]').forEach(function (tr) { tr.addEventListener('click', function () { navigate('users/' + tr.getAttribute('data-id')); }); });
        document.querySelectorAll('#' + ids.list + ' button.sort').forEach(function (b) {
          b.addEventListener('click', function () { var k = b.getAttribute('data-k'); sort = { key: k, dir: sort.key === k ? -sort.dir : (k === 'name' ? 1 : -1) }; draw(); });
        });
      }
      if (!users.length) fill(ids.list, empty('No users', 'No users were found on this server.', 'users'));
      else draw();
    }, ids.list);
  }

  function pageUser(root, userId, alive) {
    var ids = { head: nid(), kpis: nid(), series: nid(), heat: nid(), hours: nid(), days: nid(), genres: nid(), actors: nid(), directors: nid(), series2: nid(), movies: nid(), types: nid(), clients: nid(), devices: nid(), hist: nid(), music: nid() };
    root.innerHTML = '<a class="back" href="#" data-go="users">' + icon('chevronLeft', 'sm') + 'All users</a><div id="' + ids.head + '">' + skeleton(64) + '</div>' +
      '<div class="grid g-kpi" id="' + ids.kpis + '"></div>' +
      card({ title: 'Viewing activity', tools: seg('uMetric', [['plays', 'Plays'], ['hours', 'Hours watched']], 'hours'), bodyId: ids.series, h: 230 }) +
      '<div class="grid g-21">' + card({ title: 'Viewing habits', hint: 'When this user watches, in your local time', bodyId: ids.heat, h: 200 }) + '<section class="card"><div class="card-head"><h2>By hour</h2></div><div id="' + ids.hours + '"></div><div class="card-head" style="margin:18px 0 10px"><h2>By day</h2></div><div id="' + ids.days + '"></div></section></div>' +
      '<div class="grid g-3">' + card({ title: 'Favourite genres', bodyId: ids.genres }) + card({ title: 'Favourite actors', bodyId: ids.actors }) + card({ title: 'Favourite directors', bodyId: ids.directors }) + '</div>' +
      '<div class="grid g-2">' + card({ title: 'Most watched TV series', bodyId: ids.series2, h: 220 }) + card({ title: 'Most watched movies', bodyId: ids.movies, h: 220 }) + '</div>' +
      '<div class="grid g-3">' + card({ title: 'Media types', bodyId: ids.types }) + card({ title: 'Clients', bodyId: ids.clients }) + card({ title: 'Devices', bodyId: ids.devices }) + '</div>' +
      '<div id="' + ids.music + '"></div>' +
      card({ title: 'Playback history', tools: '<input type="search" id="hSearch" placeholder="Search titles" aria-label="Search history"><button class="btn sm" id="uExportCsv">' + icon('download', 'sm') + 'CSV</button><button class="btn sm" id="uExportJson">' + icon('download', 'sm') + 'JSON</button>', bodyId: ids.hist, h: 300 });

    load(alive, api('user', rangeParams({ userId: userId })), function (d) {
      var u = d.user, s = d.summary, pv = d.previous;
      byId('pageTitle').textContent = u.name || 'User';
      subtitle(computeRange(state.range).label);
      fill(ids.head, '<div class="user-head">' + avatar(u, true) + '<div><h2>' + esc(u.name) + '</h2><div class="muted small">Last active ' + esc(fmtRel(u.lastActive)) + (d.firstPlayed ? ' · first playback recorded ' + esc(fmtDate(d.firstPlayed)) : '') + (u.isAdministrator ? ' · Administrator' : '') + '</div></div></div>');
      fill(ids.kpis, [
        kpi('Watch time', 'clock', durValue(s.watchSeconds), delta(s.watchSeconds, pv && pv.watchSeconds)),
        kpi('Plays', 'play', fmtNum(s.plays), delta(s.plays, pv && pv.plays)),
        kpi('Movies watched', 'film', fmtNum(s.moviesWatched), '<span>' + fmtNum(s.moviePlays) + ' plays</span>'),
        kpi('Episodes watched', 'tv', fmtNum(s.episodesWatched), '<span>' + fmtNum(s.episodePlays) + ' plays</span>'),
        kpi('Avg. session', 'activity', durValue(s.avgSessionSeconds), delta(s.avgSessionSeconds, pv && pv.avgSessionSeconds)),
        kpi('Active days', 'calendar', fmtNum(s.activeDays), s.days ? '<span>of ' + fmtNum(s.days) + ' days</span>' : ''),
        kpi('Completed', 'check', fmtNum(s.completed), s.plays ? '<span>' + fmtPct(s.completed / s.plays * 100, 0) + ' of plays</span>' : ''),
        kpi('Last activity', 'clock', esc(fmtRel(u.lastActive)), u.lastPlayed ? '<span>Last played ' + esc(fmtRel(u.lastPlayed)) + '</span>' : ''),
      ].join(''));

      var ser = d.series, metric = 'hours';
      function drawS() {
        var val = function (pt) { return metric === 'plays' ? pt.plays : pt.seconds; };
        var cur = ser.current;
        if (!cur.some(function (pt) { return val(pt) > 0; })) { fill(ids.series, empty('No playback in this period', '')); return; }
        var series = [{ name: 'This period', color: 'var(--s1)', values: cur.map(val), area: true }];
        if (ser.previous && ser.previous.length) series.push({ name: 'Previous period', color: 'var(--prev)', dashed: true, values: cur.map(function (_, i) { return ser.previous[i] ? val(ser.previous[i]) : null; }) });
        var n = fill(ids.series, '<div class="chart"></div>');
        C.line(n.firstChild, { labels: cur.map(function (p) { return p.t; }), series: series, fmt: metric === 'plays' ? fmtNum : fmtHours, fmtAxis: metric === 'plays' ? fmtCompact : fmtHoursAxis, xLabel: function (i) { return fmtBucket(cur[i].t, ser.bucket); }, tipTitle: function (i) { return fmtBucketLong(cur[i].t, ser.bucket); }, height: 220 });
        n.insertAdjacentHTML('beforeend', legend(series.map(function (x) { return { label: x.name, color: x.color, line: !x.dashed, dashed: x.dashed }; })));
      }
      drawS();
      onSeg('uMetric', function (v) { metric = v; drawS(); });
      drawPatterns(d.patterns, ids);
      var hb = function (id, rows, color) {
        var n = fill(id, '<div></div>');
        if (!rows.length) { n.innerHTML = '<div class="faint small">No data for this period</div>'; return; }
        C.hbars(n.firstChild, rows.map(function (g) { return { label: g.name, value: g.seconds || g.plays, display: g.seconds != null ? fmtHours(g.seconds) : fmtNum(g.plays), sub: g.plays != null ? fmtNum(g.plays) + ' plays' : '' }; }), { color: color });
      };
      hb(ids.genres, d.genres, 'var(--s1)');
      hb(ids.actors, d.actors, 'var(--s1)');
      hb(ids.directors, d.directors, 'var(--s1)');
      fill(ids.series2, rankList(d.topSeries, function (r) { return r.seconds; }, function (r) { return fmtNum(r.plays) + ' episodes played'; }, { fmt: fmtHours, emptyText: 'No TV watched in this period.' }));
      fill(ids.movies, rankList(d.topMovies, function (r) { return r.seconds; }, function (r) { return (r.year ? r.year + ' · ' : '') + fmtNum(r.plays) + ' play' + (r.plays === 1 ? '' : 's'); }, { fmt: fmtHours, emptyText: 'No movies watched in this period.' }));
      drawTypes(ids.types, d.types);
      hb(ids.clients, d.clients.map(function (c) { return { name: c.name, plays: c.plays, seconds: c.seconds }; }), 'var(--s1)');
      hb(ids.devices, d.devices.map(function (c) { return { name: c.name, plays: c.plays, seconds: c.seconds }; }), 'var(--s1)');
      if (d.topMusic && d.topMusic.length) fill(ids.music, card({ title: 'Most played music', body: rankList(d.topMusic, function (r) { return r.plays; }, null, { unit: function () { return 'plays'; } }) }));
    });

    historyTable(alive, ids.hist, { userId: userId }, 'hSearch');
    byId('uExportCsv').addEventListener('click', function () { download('export', rangeParams({ dataset: 'history', format: 'csv', userId: userId })); });
    byId('uExportJson').addEventListener('click', function () { download('export', rangeParams({ dataset: 'report', format: 'json', userId: userId })); });
  }

  function historyTable(alive, slot, filters, searchId) {
    var offset = 0, limit = 25, search = '';
    function draw() {
      load(alive, api('history', rangeParams(Object.assign({ limit: limit, offset: offset, search: search }, filters))), function (d) {
        if (!d.items.length) { fill(slot, empty(search ? 'No matches' : 'No playback history', search ? 'Try a different search.' : 'Sessions appear here once playback is recorded in this period.', 'clock')); return; }
        fill(slot, '<div class="table-wrap"><table class="data"><thead><tr><th>When</th><th>Title</th>' + (filters.userId ? '' : '<th>User</th>') + '<th class="n">Watched</th><th class="n hide-sm">Progress</th><th class="hide-sm">Device</th><th class="hide-sm">Method</th></tr></thead><tbody>' + d.items.map(function (h) {
          var tt = itemTitle(h);
          var m = h.playMethod || 'Unknown';
          return '<tr class="click" data-sid="' + h.id + '"><td class="tnum" style="white-space:nowrap">' + esc(fmtDateTime(h.startedAt)) + '</td><td style="min-width:180px"><div style="font-weight:550">' + esc(tt.t) + '</div><div class="faint small">' + esc(tt.s) + '</div></td>' +
            (filters.userId ? '' : '<td>' + esc(h.userName || '–') + '</td>') +
            '<td class="n">' + fmtDur(h.playSeconds) + (h.state === 'active' ? '<div class="faint small">in progress</div>' : '') + '</td>' +
            '<td class="n hide-sm">' + (h.completed ? '<span class="badge done">' + icon('check', 'sm') + 'Completed</span>' : h.progressPct != null ? fmtPct(h.progressPct, 0) : '–') + '</td>' +
            '<td class="hide-sm"><div>' + esc(h.device || '–') + '</div><div class="faint small">' + esc(h.client || '') + '</div></td>' +
            '<td class="hide-sm"><span class="badge ' + (m === 'Transcode' ? 'transcode' : 'direct') + '"><i style="background:' + (METHOD_COLORS[m] || 'var(--prev)') + '"></i>' + esc(METHOD_LABELS[m] || m) + '</span></td></tr>';
        }).join('') + '</tbody></table></div><div class="pager"><span>' + fmtNum(offset + 1) + '–' + fmtNum(offset + d.items.length) + ' of ' + fmtNum(d.total) + '</span><span class="actions"><button class="btn sm" data-p="-1"' + (offset ? '' : ' disabled') + '>Previous</button><button class="btn sm" data-p="1"' + (offset + limit < d.total ? '' : ' disabled') + '>Next</button></span></div>');
        var n = byId(slot);
        n.querySelectorAll('tr[data-sid]').forEach(function (tr) { tr.addEventListener('click', function () { showSession(tr.getAttribute('data-sid')); }); });
        n.querySelectorAll('button[data-p]').forEach(function (b) { b.addEventListener('click', function () { offset = Math.max(0, offset + (+b.getAttribute('data-p')) * limit); draw(); }); });
      }, slot);
    }
    draw();
    var s = byId(searchId), t;
    if (s) s.addEventListener('input', function () { clearTimeout(t); t = setTimeout(function () { search = s.value.trim(); offset = 0; draw(); }, 300); });
  }

  // ---------------------------------------------------------------- Library
  function pageLibrary(root, args, alive) {
    var tab = args[0] || 'overview';
    var tabs = [['overview', 'Overview'], ['movies', 'Movies'], ['tv', 'TV shows'], ['music', 'Music'], ['growth', 'Growth']];
    root.innerHTML = '<div>' + seg('libTabs', tabs, tab) + '</div><div id="libBody" style="display:flex;flex-direction:column;gap:18px"></div>';
    onSeg('libTabs', function (v) { navigate('library/' + v); });
    var body = byId('libBody');
    subtitle(tab === 'growth' ? computeRange(state.range).label : 'Current library contents');
    byId('rangeControl').style.visibility = tab === 'growth' || tab === 'music' ? '' : 'hidden';
    ({ overview: libOverview, movies: libMovies, tv: libTv, music: libMusic, growth: libGrowth }[tab] || libOverview)(body, alive);
  }

  function scanNotice(data) {
    if (data && data.lastLibraryScanAt) return '<div class="faint small">Library indexed ' + esc(fmtRel(data.lastLibraryScanAt)) + '. Updates as items are added; full re-scan per your snapshot interval.</div>';
    return '<div class="notice warn">' + icon('alert', 'sm') + '<div>The library has not been indexed yet. It is indexed automatically after startup, or you can <a href="#" id="scanNow">scan it now</a>.</div></div>';
  }
  function bindScan() {
    var a = byId('scanNow');
    if (a) a.addEventListener('click', function (e) { e.preventDefault(); api('scan', null, 'POST', {}).then(function () { toast('Library scan started. Refresh in a minute.'); }).catch(function (err) { toast(err.message, true); }); });
  }

  function libOverview(body, alive) {
    var id = nid();
    body.innerHTML = '<div id="' + id + '">' + skeleton(300) + '</div>';
    load(alive, api('library'), function (d) {
      var t = d.libraries.reduce(function (a, l) { a.m += l.movies; a.s += l.series; a.e += l.episodes; a.t += l.tracks; return a; }, { m: 0, s: 0, e: 0, t: 0 });
      fill(id, scanNotice(d.data) + '<div class="grid g-kpi" style="margin-top:14px">' +
        kpi('Playable items', 'library', fmtNum(d.totalItems), '') + kpi('Storage used', 'drive', esc(fmtBytes(d.totalSizeBytes)), '') +
        kpi('Total runtime', 'clock', durValue(d.totalRuntimeTicks / 1e7), '') + kpi('Movies · Series', 'film', fmtNum(t.m) + ' <small>·</small> ' + fmtNum(t.s), '<span>' + fmtNum(t.e) + ' episodes · ' + fmtNum(t.t) + ' tracks</span>') + '</div>' +
        '<div class="grid g-21" style="margin-top:16px">' + card({ title: 'Libraries', body: d.libraries.length ? '<div class="table-wrap"><table class="data"><thead><tr><th>Library</th><th class="n">Movies</th><th class="n">Series</th><th class="n">Episodes</th><th class="n">Tracks</th><th class="n">Size</th></tr></thead><tbody>' + d.libraries.map(function (l) {
          return '<tr><td style="font-weight:550">' + esc(l.name) + '</td><td class="n">' + fmtNum(l.movies) + '</td><td class="n">' + fmtNum(l.series) + '</td><td class="n">' + fmtNum(l.episodes) + '</td><td class="n">' + fmtNum(l.tracks) + '</td><td class="n">' + esc(fmtBytes(l.sizeBytes)) + '</td></tr>';
        }).join('') + '</tbody></table></div>' : empty('No libraries indexed', '') }) +
        card({ title: 'Storage by library', bodyId: id + 's', body: '<div></div>' }) + '</div>');
      C.share(byId(id + 's').firstChild, d.libraries.slice(0, 8).map(function (l, i) { return { label: l.name, value: l.sizeBytes, color: 'var(--s' + (i + 1) + ')', display: fmtBytes(l.sizeBytes) }; }), { aria: 'Storage by library' });
      bindScan();
    }, id);
  }

  function breakdownCards(b, keys) {
    return '<div class="grid g-3">' + keys.map(function (k) {
      var rows = (b[k[0]] || []).filter(function (r) { return r.count > 0; });
      var total = rows.reduce(function (a, r) { return a + r.count; }, 0);
      var id = nid();
      setTimeout(function () {
        var n = byId(id);
        if (n) C.hbars(n, rows.map(function (r) { return { label: k[2] ? k[2](r.name) : r.name, value: r.count, display: fmtNum(r.count), sub: total ? fmtPct(r.count / total * 100, 0) : '' }; }), { tip: function (it) { return '<div class="tt-h">' + esc(it.label) + '</div>' + C.row(null, 'Items', it.display); } });
      });
      return card({ title: k[1], bodyId: id, body: ' ' });
    }).join('') + '</div>';
  }
  var upper = function (s) { return s && s !== 'Unknown' ? String(s).toUpperCase() : s; };
  var lang = function (s) {
    if (!s || s === 'Unknown' || s === 'und') return 'Unknown';
    try { return new Intl.DisplayNames(undefined, { type: 'language' }).of(s.length === 3 ? ({ eng: 'en', fre: 'fr', fra: 'fr', ger: 'de', deu: 'de', spa: 'es', ita: 'it', jpn: 'ja', kor: 'ko', chi: 'zh', zho: 'zh', rus: 'ru', por: 'pt', dut: 'nl', nld: 'nl', swe: 'sv', nor: 'no', dan: 'da', fin: 'fi', pol: 'pl', hin: 'hi', ara: 'ar', tur: 'tr' }[s] || s) : s) || s; } catch (e) { return s; }
  };

  function libMovies(body, alive) {
    var id = nid();
    body.innerHTML = '<div id="' + id + '">' + skeleton(300) + '</div>';
    load(alive, Promise.all([api('library/movies'), api('library')]), function (res) {
      var d = res[0], info = res[1].data;
      if (!d.count) { fill(id, scanNotice(info) + empty('No movies indexed', 'Movies appear here once a library scan has completed.', 'film')); bindScan(); return; }
      var b = d.breakdowns;
      var years = (b.year || []).filter(function (y) { return /^\d{4}$/.test(y.name); });
      var yId = nid(), wId = nid();
      fill(id, scanNotice(info) + '<div class="grid g-kpi" style="margin-top:14px">' +
        kpi('Movies', 'film', fmtNum(d.count), '') + kpi('Storage used', 'drive', esc(fmtBytes(d.sizeBytes)), d.count ? '<span>' + esc(fmtBytes(d.sizeBytes / d.count)) + ' average</span>' : '') +
        kpi('Total runtime', 'clock', durValue(d.runtimeTicks / 1e7), '') + kpi('Average length', 'clock', durValue(d.avgRuntimeTicks / 1e7), '') + '</div>' +
        '<div class="grid g-21" style="margin-top:16px">' + card({ title: 'Movies by release year', bodyId: yId, body: '<div class="chart"></div>' }) + card({ title: 'Watched vs unwatched', hint: 'Watched = marked played by any user, or completed in MediaStats history', bodyId: wId, body: '<div></div>' }) + '</div>' +
        '<div style="margin-top:16px">' + breakdownCards(b, [['genre', 'Genres'], ['decade', 'Decade released'], ['resolution', 'Resolution'], ['videoCodec', 'Video codec', upper], ['audioCodec', 'Audio codec', upper], ['container', 'Container', upper], ['language', 'Audio language', lang], ['certification', 'Certification'], ['videoRange', 'Dynamic range']]) + '</div>' +
        '<div class="grid g-2" style="margin-top:16px">' + card({ title: 'Recently added', body: posterRow(d.recentlyAdded, function (r) { return 'Added ' + fmtRel(r.dateAdded); }) }) + card({ title: 'Never watched', hint: fmtNum(d.neverWatchedCount) + ' movies have never been played · longest-waiting first', body: posterRow(d.neverWatched, function (r) { return 'Added ' + fmtDate(r.dateAdded); }) }) + '</div>' +
        '<div class="grid g-2" style="margin-top:16px">' + card({ title: 'Oldest movies', body: posterRow(d.oldest) }) + card({ title: 'Newest movies', body: posterRow(d.newest) }) + '</div>');
      C.share(byId(wId).firstChild, [{ label: 'Watched', value: d.watched, color: 'var(--s1)', display: fmtNum(d.watched) }, { label: 'Unwatched', value: d.unwatched, color: 'var(--prev)', display: fmtNum(d.unwatched) }], { aria: 'Watched vs unwatched movies' });
      if (years.length) {
        var y0 = +years[0].name, y1 = +years[years.length - 1].name, map = {};
        years.forEach(function (y) { map[y.name] = y.count; });
        var labels = [];
        for (var y = y0; y <= y1; y++) labels.push(String(y));
        C.bars(byId(yId).firstChild, { labels: labels, values: labels.map(function (l) { return map[l] || 0; }), color: 'var(--s1)', fmt: fmtNum, height: 190, aria: 'Movies by release year', tip: function (i) { return '<div class="tt-h">' + labels[i] + '</div>' + C.row('var(--s1)', 'Movies', fmtNum(map[labels[i]] || 0)); }, xLabel: function (i) { return +labels[i] % 10 === 0 ? labels[i] : ''; } });
      } else fill(yId, empty('No release years', ''));
      bindScan();
    }, id);
  }

  function libTv(body, alive) {
    var id = nid();
    body.innerHTML = '<div id="' + id + '">' + skeleton(300) + '</div>';
    load(alive, Promise.all([api('library/tv'), api('library')]), function (res) {
      var d = res[0], info = res[1].data;
      if (!d.series) { fill(id, scanNotice(info) + empty('No TV shows indexed', 'TV shows appear here once a library scan has completed.', 'tv')); bindScan(); return; }
      var wId = nid();
      var seriesRow = function (r) { return { id: r.id, name: r.name, type: 'Series' }; };
      fill(id, scanNotice(info) + '<div class="grid g-kpi" style="margin-top:14px">' +
        kpi('Series', 'tv', fmtNum(d.series), '<span>' + fmtNum(d.avgEpisodesPerSeries) + ' episodes per series</span>') + kpi('Seasons · Episodes', 'library', fmtNum(d.seasons) + ' <small>·</small> ' + fmtNum(d.episodes), '') +
        kpi('Storage used', 'drive', esc(fmtBytes(d.sizeBytes)), '') + kpi('Total runtime', 'clock', durValue(d.runtimeTicks / 1e7), '') + '</div>' +
        '<div class="grid g-3" style="margin-top:16px">' + card({ title: 'Watched vs unwatched episodes', bodyId: wId, body: '<div></div>' }) +
        card({ title: 'Most episodes', body: rankList(d.mostEpisodes.map(seriesRow).map(function (r, i) { r.v = d.mostEpisodes[i].episodes; r.sub = d.mostEpisodes[i].seasons + ' seasons'; return r; }), function (r) { return r.v; }, function (r) { return r.sub; }, { unit: function () { return 'episodes'; } }) }) +
        card({ title: 'Most seasons', body: rankList(d.mostSeasons.map(seriesRow).map(function (r, i) { r.v = d.mostSeasons[i].seasons; r.sub = d.mostSeasons[i].episodes + ' episodes'; return r; }), function (r) { return r.v; }, function (r) { return r.sub; }, { unit: function () { return 'seasons'; } }) }) + '</div>' +
        '<div class="grid g-2" style="margin-top:16px">' + card({ title: 'Most unwatched episodes', hint: 'Series with the biggest backlog', body: rankList(d.mostUnwatched.map(seriesRow).map(function (r, i) { r.v = d.mostUnwatched[i].unwatched; r.sub = 'of ' + d.mostUnwatched[i].episodes + ' episodes'; return r; }), function (r) { return r.v; }, function (r) { return r.sub; }, { color: 'var(--s2)', unit: function () { return 'unwatched'; } }) }) +
        card({ title: 'Recently added episodes', body: d.recentEpisodes.length ? '<div class="rank-list">' + d.recentEpisodes.map(function (e) { var r = { id: e.id, type: 'Episode', seriesId: e.seriesId, seriesName: e.seriesName, name: e.name, season: e.season, episode: e.episode }; var tt = itemTitle(r); return '<button class="rank-item noimg" data-id="' + esc(e.seriesId || e.id) + '" style="grid-template-columns:38px minmax(0,1fr) auto">' + posterFor(r) + '<span style="min-width:0"><div class="t">' + esc(tt.t) + '</div><div class="s">' + esc(tt.s) + '</div></span><span class="faint small">' + esc(fmtRel(e.dateAdded)) + '</span></button>'; }).join('') + '</div>' : empty('None', '') }) + '</div>' +
        '<div style="margin-top:16px">' + card({ title: 'Recently added series', body: posterRow(d.recentSeries.map(function (r) { r.type = 'Series'; return r; }), function (r) { return 'Added ' + fmtRel(r.dateAdded); }) }) + '</div>' +
        '<div style="margin-top:16px">' + breakdownCards(d.breakdowns, [['genre', 'Series genres'], ['resolution', 'Episode resolution'], ['videoCodec', 'Video codec', upper], ['audioCodec', 'Audio codec', upper], ['language', 'Audio language', lang], ['videoRange', 'Dynamic range']]) + '</div>');
      C.share(byId(wId).firstChild, [{ label: 'Watched', value: d.watchedEpisodes, color: 'var(--s1)', display: fmtNum(d.watchedEpisodes) }, { label: 'Unwatched', value: d.unwatchedEpisodes, color: 'var(--prev)', display: fmtNum(d.unwatchedEpisodes) }], { aria: 'Watched vs unwatched episodes' });
      bindScan();
    }, id);
  }

  function libMusic(body, alive) {
    var id = nid();
    body.innerHTML = '<div id="' + id + '">' + skeleton(300) + '</div>';
    var p = rangeParams();
    load(alive, Promise.all([api('library/music'), api('top', Object.assign({ kind: 'artists', metric: 'plays', limit: 10 }, p)), api('top', Object.assign({ kind: 'albums', metric: 'plays', limit: 10 }, p)), api('top', Object.assign({ kind: 'music', metric: 'plays', limit: 10 }, p))]), function (res) {
      var d = res[0];
      if (!d.tracks) { fill(id, empty('No music indexed', 'Music libraries appear here once a library scan has completed.', 'music')); return; }
      var gId = nid(), cId = nid();
      fill(id, '<div class="grid g-kpi">' + kpi('Artists', 'users', fmtNum(d.artists || d.trackArtists), '') + kpi('Albums', 'library', fmtNum(d.albums), '') + kpi('Tracks', 'music', fmtNum(d.tracks), '<span>' + esc(fmtBytes(d.sizeBytes)) + '</span>') + kpi('Total runtime', 'clock', durValue(d.runtimeTicks / 1e7), '') + '</div>' +
        '<div class="section-title" style="margin-top:20px">Popularity · ' + esc(computeRange(state.range).label) + '</div>' +
        '<div class="grid g-3" style="margin-top:12px">' + card({ title: 'Most played artists', body: rankList(res[1], function (r) { return r.plays; }, function (r) { return fmtNum(r.viewers) + ' listener' + (r.viewers === 1 ? '' : 's'); }, { noImage: true, emptyText: 'No music played in this period.' }) }) +
        card({ title: 'Most played albums', body: rankList(res[2].map(function (r) { r.type = 'MusicAlbum'; return r; }), function (r) { return r.plays; }, function (r) { return r.artist || ''; }, { emptyText: 'No music played in this period.' }) }) +
        card({ title: 'Most played tracks', body: rankList(res[3], function (r) { return r.plays; }, null, { emptyText: 'No music played in this period.' }) }) + '</div>' +
        '<div class="grid g-2" style="margin-top:16px">' + card({ title: 'Genres', bodyId: gId, body: '<div></div>' }) + card({ title: 'Formats', bodyId: cId, body: '<div></div>' }) + '</div>');
      C.hbars(byId(gId).firstChild, d.genres.map(function (g) { return { label: g.name, value: g.count, display: fmtNum(g.count) }; }));
      C.hbars(byId(cId).firstChild, d.codecs.map(function (g) { return { label: upper(g.name), value: g.count, display: fmtNum(g.count), sub: fmtBytes(g.sizeBytes) }; }));
    }, id);
  }

  function libGrowth(body, alive) {
    var bucket = lsGet('growthBucket') || 'month';
    var ids = { added: nid(), count: nid(), size: nid(), note: nid() };
    body.innerHTML = '<div id="' + ids.note + '"></div>' + card({ title: 'Items added', hint: 'From each item\'s "date added" on the server (includes items added before MediaStats was installed; deleted items are not counted)', tools: seg('gBucket', [['day', 'Daily'], ['week', 'Weekly'], ['month', 'Monthly']], bucket), bodyId: ids.added, h: 240 }) +
      '<div class="grid g-2">' + card({ title: 'Library size over time', hint: 'Item counts from daily snapshots', bodyId: ids.count, h: 220 }) + card({ title: 'Storage over time', hint: 'Total file size from daily snapshots', bodyId: ids.size, h: 220 }) + '</div>';
    onSeg('gBucket', function (v) { lsSet('growthBucket', v); bucket = v; draw(); });
    var GROWTH_TYPES = [['Movie', 'Movies'], ['Episode', 'Episodes'], ['Series', 'Series'], ['Audio', 'Tracks'], ['MusicVideo', 'Music videos']];
    function draw() {
      load(alive, api('growth', rangeParams({ bucket: bucket })), function (d) {
        var info = d.data || {};
        fill(ids.note, info.firstSnapshotDay ? '<div class="notice">' + icon('info', 'sm') + '<div>Library snapshots have been recorded since <b>' + esc(fmtDate(info.firstSnapshotDay * 86400)) + '</b>. Size-over-time charts start from that date.</div></div>' : '<div class="notice warn">' + icon('alert', 'sm') + '<div>No library snapshots yet. The first one is recorded after the initial library scan.</div></div>');
        var types = GROWTH_TYPES.filter(function (t) { return d.added.some(function (p) { return p[t[0]] > 0; }); });
        if (!d.added.length) fill(ids.added, empty('Nothing added in this period', ''));
        else {
          var labels = d.added.map(function (p) { return p.date; });
          var long = function (s) { var p = s.split('-'); var dd = new Date(Date.UTC(+p[0], +p[1] - 1, +p[2])); return bucket === 'month' ? dd.toLocaleDateString(undefined, { timeZone: 'UTC', month: 'long', year: 'numeric' }) : (bucket === 'week' ? 'Week of ' : '') + dd.toLocaleDateString(undefined, { timeZone: 'UTC', day: 'numeric', month: 'short', year: 'numeric' }); };
          var short = function (s) { var p = s.split('-'); var dd = new Date(Date.UTC(+p[0], +p[1] - 1, +p[2])); return bucket === 'month' ? dd.toLocaleDateString(undefined, { timeZone: 'UTC', month: 'short', year: '2-digit' }) : dd.toLocaleDateString(undefined, { timeZone: 'UTC', day: 'numeric', month: 'short' }); };
          var series = types.map(function (t, i) { return { name: t[1], color: 'var(--s' + (i + 1) + ')', values: d.added.map(function (p) { return p[t[0]] || 0; }) }; });
          var n = fill(ids.added, '<div class="chart"></div>');
          C.stacked(n.firstChild, { labels: labels, series: series, fmt: fmtNum, xLabel: function (i) { return short(labels[i]); }, tipTitle: function (i) { return long(labels[i]); }, height: 230, aria: 'Items added per period' });
          n.insertAdjacentHTML('beforeend', legend(series.map(function (s) { return { label: s.name, color: s.color, value: fmtNum(s.values.reduce(function (a, b) { return a + b; }, 0)) }; })));
        }
        var snaps = d.snapshots;
        if (!snaps.length) { fill(ids.count, empty('No snapshots yet', '')); fill(ids.size, empty('No snapshots yet', '')); return; }
        var sTypes = GROWTH_TYPES.filter(function (t) { return t[0] !== 'Series' && snaps.some(function (p) { return p[t[0]] > 0; }); });
        var lbl = snaps.map(function (p) { return p.day; });
        var cs = sTypes.map(function (t, i) { return { name: t[1], color: 'var(--s' + (i + 1) + ')', values: snaps.map(function (p) { return p[t[0]] || 0; }) }; });
        var cn = fill(ids.count, '<div class="chart"></div>');
        C.line(cn.firstChild, { labels: lbl, series: cs, fmt: fmtNum, fmtAxis: fmtCompact, xLabel: function (i) { return fmtBucket(lbl[i], 'day'); }, tipTitle: function (i) { return fmtBucketLong(lbl[i], 'day'); }, height: 210, aria: 'Library item counts over time' });
        cn.insertAdjacentHTML('beforeend', legend(cs.map(function (s) { return { label: s.name, color: s.color, line: true, value: fmtNum(s.values[s.values.length - 1]) }; })));
        var sn = fill(ids.size, '<div class="chart"></div>');
        C.line(sn.firstChild, { labels: lbl, series: [{ name: 'Storage', color: 'var(--s1)', area: true, values: snaps.map(function (p) { return p.sizeBytes; }) }], fmt: fmtBytes, xLabel: function (i) { return fmtBucket(lbl[i], 'day'); }, tipTitle: function (i) { return fmtBucketLong(lbl[i], 'day'); }, height: 210, aria: 'Storage over time' });
      }, ids.added);
    }
    draw();
  }

  // ---------------------------------------------------------------- Playback
  // ---------------------------------------------------------------- Missing
  function pageMissing(root, args, alive) {
    var tab = args[0] === 'movies' ? 'movies' : 'tv';
    missFilter = '';
    root.innerHTML = '<div>' + seg('missTabs', [['tv', 'TV shows'], ['movies', 'Movie collections']], tab) + '</div><div id="missBody" style="display:flex;flex-direction:column;gap:18px"></div>';
    onSeg('missTabs', function (v) { navigate('missing/' + v); });
    byId('rangeControl').style.visibility = 'hidden';
    subtitle(tab === 'movies' ? 'Movies you do not have from collections you have started' : 'Aired episodes you do not have');
    (tab === 'movies' ? missingMovies : missingTv)(byId('missBody'), alive);
  }

  function seasonLabel(n) { return n === 0 ? 'Specials' : 'Season ' + n; }
  function matches(text, q) { return !q || String(text || '').toLowerCase().indexOf(q) >= 0; }

  function missingTv(body, alive) {
    var specials = lsGet('missing.specials') === '1';
    var id = nid();
    slot(body, id);
    load(alive, api('missing/tv', { specials: specials ? '1' : '0' }), function (d) {
      var t = d.totals, rows = d.series;
      var notes = '';
      if (d.source === 'tmdb') {
        notes += tmdbNotes(d, 'series');
        if (d.unmatched) notes += '<div class="notice">' + icon('info', 'sm') + '<div>' + fmtNum(d.unmatched) + ' of ' + fmtNum(d.seriesTotal) + ' series could not be matched on TMDb (no TMDb, TVDB or IMDb id in their metadata) and are not checked.</div></div>';
      } else {
        if (!d.indexed) notes += scanNotice(d.data);
        notes += '<div class="notice">' + icon('info', 'sm') + '<div>Without a TMDb key this only shows the missing episodes your server keeps itself, and recent Emby versions keep only upcoming ones. Add a free TMDb API key in <a href="#" data-go="settings">Settings → Missing content</a> to compare every series against TMDb.</div></div>';
      }
      fill(id, notes + '<div class="grid g-kpi"' + (notes ? ' style="margin-top:14px"' : '') + '>' +
        kpi('Series with gaps', 'tv', fmtNum(t.series), '') +
        kpi('Missing seasons', 'library', fmtNum(t.wholeSeasons), '<span>' + fmtNum(t.seasons - t.wholeSeasons) + ' more partly missing</span>') +
        kpi('Missing episodes', 'missing', fmtNum(t.episodes), '') +
        kpi('Not aired yet', 'calendar', fmtNum(t.upcoming), '<span>Not counted as missing</span>') + '</div>' +
        '<div style="margin-top:16px">' + card({
          title: 'Series with missing episodes', hint: 'Click a season to see its episodes',
          tools: '<input type="search" id="missQ" placeholder="Filter series" aria-label="Filter series" style="width:180px" value="' + esc(missFilter) + '"><label class="muted small" style="display:flex;gap:8px;align-items:center">Specials <span class="switch"><input type="checkbox" id="missSpecials"' + (specials ? ' checked' : '') + ' aria-label="Include specials"><span></span></span></label>' + (d.source === 'tmdb' ? recheckButton(d) : ''),
          bodyId: id + 'l', body: ' ',
        }) + '</div>');
      var list = byId(id + 'l');
      var draw = function (q) {
        var shown = rows.filter(function (s) { return matches(s.name, q); });
        if (!rows.length) {
          list.innerHTML = d.refreshing || d.pending ? empty('Still checking', 'Series with gaps appear here as they are checked on TMDb.', 'refresh')
            : empty('Nothing missing', d.source === 'tmdb' ? 'Every aired episode TMDb lists for your series is in your library.' : 'Your server has not listed any aired episodes as missing.', 'check');
          return;
        }
        if (!shown.length) { list.innerHTML = empty('No matches', 'No series match that filter.', 'search'); return; }
        list.innerHTML = '<div class="miss-list">' + shown.map(function (s) {
          var idx = rows.indexOf(s);
          return '<div class="miss-row">' + posterFor({ id: s.id, type: 'Series', name: s.name }) + '<div style="min-width:0"><div class="t">' + esc(s.name) + '</div><div class="s">' +
            fmtNum(s.missingEpisodes) + ' missing episode' + (s.missingEpisodes === 1 ? '' : 's') + (s.wholeSeasons ? ' · ' + s.wholeSeasons + ' whole season' + (s.wholeSeasons === 1 ? '' : 's') : '') + '</div><div class="chips">' +
            s.seasons.map(function (x, j) {
              return '<button type="button" class="chip season' + (x.whole ? ' whole' : '') + '" data-s="' + idx + '" data-n="' + j + '" title="' + esc(x.whole ? 'None of this season is in your library' : x.missing + ' of ' + x.total + ' episodes missing') + '">' + esc(seasonLabel(x.season)) +
                '<small>' + (x.whole ? 'all ' + x.total : x.missing + ' of ' + x.total) + '</small></button>';
            }).join('') + '</div></div></div>';
        }).join('') + '</div>';
      };
      draw(missFilter.toLowerCase());
      byId('missQ').addEventListener('input', function (e) { missFilter = e.target.value.trim(); draw(missFilter.toLowerCase()); });
      byId('missSpecials').addEventListener('change', function (e) { lsSet('missing.specials', e.target.checked ? '1' : '0'); missingTv(body, alive); });
      bindRecheck(d, function () { missingTv(body, alive); });
      list.addEventListener('click', function (e) {
        var b = e.target.closest('button.season');
        if (!b) return;
        var s = rows[+b.getAttribute('data-s')], x = s.seasons[+b.getAttribute('data-n')];
        openDrawer(s.name + ' – ' + seasonLabel(x.season),
          '<p class="muted small" style="margin-top:0">' + (x.whole ? 'None of this season is in your library.' : 'You have ' + fmtNum(x.owned) + ' of ' + fmtNum(x.total) + ' aired episodes.') + ' ' + fmtNum(x.missing) + ' missing:</p>' +
          '<table class="data"><thead><tr><th>Episode</th><th>Title</th><th class="n">First aired</th></tr></thead><tbody>' + x.episodes.map(function (ep) {
            return '<tr><td style="white-space:nowrap">' + (ep.episode != null ? 'S' + pad(x.season) + 'E' + pad(ep.episode) : '–') + '</td><td>' + esc(ep.name || '') + '</td><td class="n" style="white-space:nowrap">' + esc(fmtDate(ep.airDate)) + '</td></tr>';
          }).join('') + '</tbody></table>');
      });
      bindScan();
    }, id);
  }

  function tmdbPoster(p) { return p ? 'https://image.tmdb.org/t/p/w185' + p : null; }

  var missFilter = '';
  /** Re-uses the current content while polling so updates do not flash a loading skeleton. */
  function slot(body, id) {
    var keep = body.firstElementChild;
    if (keep) keep.id = id; else body.innerHTML = '<div id="' + id + '">' + skeleton(320) + '</div>';
  }
  /** Progress / error notices for the background TMDb check, shared by both Missing views. */
  function tmdbNotes(d, what) {
    var html = '';
    if (d.refreshing) html += '<div class="notice">' + icon('refresh', 'sm') + '<div>Checking your library on TMDb… ' + fmtNum(d.progress.done) + ' of ' + fmtNum(d.progress.total) + ' lookups. The first check takes a few minutes; this page updates by itself.</div></div>';
    else if (d.pending && !d.error) html += '<div class="notice">' + icon('refresh', 'sm') + '<div>' + fmtNum(d.pending) + ' ' + what + ' still to check on TMDb.</div></div>';
    if (d.error) html += '<div class="notice warn">' + icon('alert', 'sm') + '<div>' + esc(d.error) + '</div></div>';
    return html;
  }
  function recheckButton(d) { return '<button class="btn sm" id="missRefresh"' + (d.refreshing ? ' disabled' : '') + ' title="Fetch everything from TMDb again">' + icon('refresh', 'sm') + 'Re-check</button>'; }
  function bindRecheck(d, reload) {
    var b = byId('missRefresh');
    if (b) b.addEventListener('click', function () {
      b.disabled = true;
      api('missing/refresh', null, 'POST', {}).then(function () { toast('Re-checking your library on TMDb'); reload(); }).catch(function (e) { toast(e.message, true); b.disabled = false; });
    });
    if (d.refreshing) pageTimers.push(setTimeout(reload, 3000));
  }

  function missingMovies(body, alive) {
    var id = nid();
    slot(body, id);
    load(alive, api('missing/movies'), function (d) {
      if (!d.configured) {
        fill(id, '<div class="notice">' + icon('info', 'sm') + '<div>Your server only knows about the movies you own, so MediaStats asks <b>TMDb</b> which other films are in each collection. Add a free TMDb API key in <a href="#" data-go="settings">Settings → Missing content</a> to turn this on.</div></div>');
        return;
      }
      var notes = tmdbNotes(d, 'movies or collections');
      if (d.unmatched) notes += '<div class="notice">' + icon('info', 'sm') + '<div>' + fmtNum(d.unmatched) + ' of ' + fmtNum(d.movies) + ' movies could not be matched on TMDb (no TMDb or IMDb id in their metadata) and are not checked.</div></div>';
      var rows = d.collections;
      fill(id, notes + '<div class="grid g-kpi"' + (notes ? ' style="margin-top:14px"' : '') + '>' +
        kpi('Collections', 'library', fmtNum(d.collectionsChecked), '<span>' + fmtNum(d.moviesWithCollection) + ' of your movies are in one</span>') +
        kpi('Complete', 'check', fmtNum(d.complete), '') +
        kpi('Incomplete', 'missing', fmtNum(rows.length), '') +
        kpi('Missing movies', 'film', fmtNum(d.missingMovies), '<span>Released films only</span>') + '</div>' +
        '<div style="margin-top:16px">' + card({
          title: 'Incomplete collections', hint: d.lastRefreshAt ? 'Collection data from TMDb, checked ' + esc(fmtRel(d.lastRefreshAt)) : 'Collection data from TMDb',
          tools: '<input type="search" id="missQ" placeholder="Filter collections" aria-label="Filter collections" style="width:180px" value="' + esc(missFilter) + '">' + recheckButton(d),
          bodyId: id + 'l', body: ' ',
        }) + '</div>');
      var list = byId(id + 'l');
      var draw = function (q) {
        var shown = rows.filter(function (c) { return matches(c.name, q) || c.missing.some(function (m) { return matches(m.title, q); }); });
        if (!rows.length) { list.innerHTML = d.refreshing || d.pending ? empty('Still checking', 'Incomplete collections appear here as they are checked.', 'refresh') : empty('Nothing missing', 'You have every released film in the collections you have started.', 'check'); return; }
        if (!shown.length) { list.innerHTML = empty('No matches', 'No collections match that filter.', 'search'); return; }
        list.innerHTML = '<div class="miss-list">' + shown.map(function (c) {
          return '<div class="miss-coll"><div class="t">' + esc(c.name) + '</div><div class="s">You have ' + fmtNum(c.owned) + ' of ' + fmtNum(c.released) + ' released' + (c.upcoming ? ' · ' + fmtNum(c.upcoming) + ' upcoming' : '') +
            (c.ownedMovies.length ? ' · Own: ' + esc(c.ownedMovies.map(function (m) { return m.name + (m.year ? ' (' + m.year + ')' : ''); }).join(', ')) : '') + '</div><div class="poster-row">' +
            c.missing.map(function (m) {
              var src = tmdbPoster(m.posterPath);
              return '<a class="poster-card" href="https://www.themoviedb.org/movie/' + encodeURIComponent(m.tmdbId) + '" target="_blank" rel="noopener noreferrer" title="' + esc(m.title) + ' on TMDb">' +
                (src ? '<img class="poster" loading="lazy" alt="" referrerpolicy="no-referrer" src="' + esc(src) + '" data-fallback="film">' : '<div class="poster poster-fallback">' + icon('film') + '</div>') +
                '<div class="t">' + esc(m.title) + '</div><div class="s">' + esc(m.releaseDate ? m.releaseDate.slice(0, 4) : '') + '</div></a>';
            }).join('') + '</div></div>';
        }).join('') + '</div>';
      };
      draw(missFilter.toLowerCase());
      byId('missQ').addEventListener('input', function (e) { missFilter = e.target.value.trim(); draw(missFilter.toLowerCase()); });
      bindRecheck(d, function () { missingMovies(body, alive); });
    }, id);
  }

  function pagePlayback(root, _, alive) {
    subtitle(computeRange(state.range).label);
    var ids = { live: nid(), kpis: nid(), methods: nid(), trend: nid(), reasons: nid(), most: nid(), q: nid(), clients: nid(), devices: nid(), kind: nid() };
    root.innerHTML = '<div id="' + ids.live + '">' + card({ title: 'Now playing', h: 90 }) + '</div><div class="grid g-kpi" id="' + ids.kpis + '">' + [1, 2, 3, 4].map(function () { return '<div class="card kpi">' + skeleton(64) + '</div>'; }).join('') + '</div>' +
      '<div class="grid g-21">' + card({ title: 'Playback method over time', hint: 'Sessions per day', bodyId: ids.trend, h: 220 }) + card({ title: 'Direct play vs transcoding', bodyId: ids.methods, h: 220 }) + '</div>' +
      '<div class="grid g-2">' + card({ title: 'Transcode reasons', hint: 'As reported by the server', bodyId: ids.reasons }) + card({ title: 'Most transcoded content', bodyId: ids.most }) + '</div>' +
      '<div class="section-title">Playback quality</div><div id="' + ids.q + '"></div>' +
      '<div class="section-title">Devices & clients</div>' +
      card({ title: 'Clients', hint: 'Direct = direct play or direct stream', bodyId: ids.clients }) +
      '<div class="grid g-2">' + card({ title: 'Devices', bodyId: ids.devices }) + card({ title: 'Browser vs app', hint: 'Inferred from the client name the server reports', bodyId: ids.kind }) + '</div>';
    loadLive(alive, ids.live, false);
    load(alive, api('playback', rangeParams()), function (d) {
      var t = d.totals;
      var direct = d.methods.filter(function (m) { return m.name === 'DirectPlay' || m.name === 'DirectStream'; }).reduce(function (a, m) { return a + m.plays; }, 0);
      fill(ids.kpis, kpi('Sessions', 'play', fmtNum(t.sessions), '') +
        kpi('Direct play / stream', 'check', t.knownMethod ? fmtPct(direct / t.knownMethod * 100) : '–', '<span>' + fmtNum(direct) + ' sessions</span>') +
        kpi('Transcoded', 'zap', t.transcodePct != null ? fmtPct(t.transcodePct) : '–', '<span>' + fmtNum(t.transcodes) + ' sessions · ' + fmtNum(t.audioOnlyTranscodes) + ' audio-only</span>') +
        kpi('Hardware transcodes', 'monitor', fmtNum(t.hardwareTranscodes), t.transcodes ? '<span>' + fmtPct(t.hardwareTranscodes / t.transcodes * 100, 0) + ' of transcodes</span>' : ''));
      C.share(fill(ids.methods, '<div></div>').firstChild, d.methods.map(function (m) { return { label: METHOD_LABELS[m.name] || m.name, value: m.plays, color: METHOD_COLORS[m.name] || 'var(--prev)', display: fmtNum(m.plays) + ' · ' + fmtHours(m.seconds) }; }), { aria: 'Sessions by playback method' });
      if (d.methodTrend.length) {
        var ms = ['DirectPlay', 'DirectStream', 'Transcode', 'Unknown'].filter(function (m) { return d.methodTrend.some(function (p) { return p[m]; }); });
        var n = fill(ids.trend, '<div class="chart"></div>');
        var lb = d.methodTrend.map(function (p) { return p.t; });
        var series = ms.map(function (m) { return { name: METHOD_LABELS[m], color: METHOD_COLORS[m], values: d.methodTrend.map(function (p) { return p[m] || 0; }) }; });
        C.stacked(n.firstChild, { labels: lb, series: series, fmt: fmtNum, xLabel: function (i) { return fmtBucket(lb[i], 'day'); }, tipTitle: function (i) { return fmtBucketLong(lb[i], 'day'); }, height: 210 });
        n.insertAdjacentHTML('beforeend', legend(series.map(function (s) { return { label: s.name, color: s.color }; })));
      } else fill(ids.trend, empty('No playback in this period', ''));
      var rN = fill(ids.reasons, '<div></div>');
      if (d.transcodeReasons.length) C.hbars(rN.firstChild, d.transcodeReasons.map(function (r) { return { label: humanize(r.name), value: r.plays, display: fmtNum(r.plays) }; }), { color: 'var(--s2)' });
      else rN.innerHTML = empty('No transcode reasons', t.transcodes ? 'The server did not report reasons for these transcodes.' : 'No sessions were transcoded in this period.', 'check');
      fill(ids.most, rankList(d.mostTranscoded, function (r) { return r.plays; }, function (r) { return fmtNum(r.viewers) + ' viewer' + (r.viewers === 1 ? '' : 's') + ' · ' + fmtHours(r.seconds); }, { color: 'var(--s2)', emptyText: 'Nothing was transcoded in this period.', unit: function () { return 'transcodes'; } }));
      var qs = [['sourceResolution', 'Source resolution'], ['deliveredResolution', 'Delivered resolution'], ['dynamicRange', 'HDR vs SDR'], ['sourceVideoCodec', 'Source video codec', upper], ['sourceAudioCodec', 'Source audio codec', upper], ['bitrate', 'Source bitrate'], ['transcodeVideoCodec', 'Transcode target codec', upper], ['hardwareAcceleration', 'Transcode acceleration'], ['videoRangeDetail', 'Video range detail']];
      fill(ids.q, '<div class="grid g-3">' + qs.map(function (q) { return card({ title: q[1], bodyId: ids.q + q[0], body: '<div></div>' }); }).join('') + '</div>');
      qs.forEach(function (q) {
        var rows = d[q[0]] || [];
        var total = rows.reduce(function (a, r) { return a + r.plays; }, 0);
        C.hbars(byId(ids.q + q[0]).firstChild, rows.map(function (r) { return { label: q[2] ? q[2](r.name) : r.name, value: r.plays, display: fmtNum(r.plays), sub: total ? fmtPct(r.plays / total * 100, 0) : '' }; }), {
          tip: function (it) { return '<div class="tt-h">' + esc(it.label) + '</div>' + C.row(null, 'Sessions', it.display) + C.row(null, 'Share', it.sub); },
        });
      });
      fill(ids.clients, d.clients.length ? '<div class="table-wrap"><table class="data"><thead><tr><th>Client</th><th class="n">Sessions</th><th class="n">Watched</th><th class="n">Users</th><th class="n">Direct</th><th class="n">Transcodes</th></tr></thead><tbody>' + d.clients.map(function (c) {
        return '<tr><td style="font-weight:550">' + esc(c.name) + '</td><td class="n">' + fmtNum(c.plays) + '</td><td class="n">' + fmtDur(c.seconds) + '</td><td class="n">' + fmtNum(c.users) + '</td><td class="n">' + fmtPct(c.directPct, 0) + '</td><td class="n">' + fmtNum(c.transcodes) + '</td></tr>';
      }).join('') + '</tbody></table></div>' : empty('No clients recorded', 'Device and client collection can be disabled in Settings.', 'monitor'));
      C.hbars(fill(ids.devices, '<div></div>').firstChild, d.devices.map(function (c) { return { label: c.name, value: c.plays, display: fmtNum(c.plays), sub: fmtHours(c.seconds) }; }));
      C.share(fill(ids.kind, '<div></div>').firstChild, d.platformKind.map(function (k, i) { return { label: k.name + (k.directPct != null ? ' · ' + fmtPct(k.directPct, 0) + ' direct' : ''), value: k.plays, color: k.name === 'Unknown' ? 'var(--prev)' : 'var(--s' + (i + 1) + ')', display: fmtNum(k.plays) + ' sessions' }; }), { aria: 'Browser vs app sessions' });
    });
  }

  // ---------------------------------------------------------------- Popularity
  var POP_KINDS = [['movies', 'Movies'], ['series', 'TV shows'], ['episodes', 'Episodes'], ['genres', 'Genres'], ['actors', 'Actors'], ['directors', 'Directors'], ['music', 'Music']];
  var POP_METRICS = [['plays', 'Plays'], ['watch', 'Watch time'], ['viewers', 'Unique viewers'], ['completion', 'Completion rate'], ['rewatch', 'Most rewatched'], ['abandoned', 'Most abandoned']];
  function pagePopularity(root, _, alive) {
    var kind = lsGet('popKind') || 'movies', metric = lsGet('popMetric') || 'plays', scope = 'range';
    var listId = nid();
    root.innerHTML = '<div class="card"><div class="filters">' + seg('popKind', POP_KINDS, kind) + '</div><div class="filters" style="margin-top:10px">' + seg('popMetric', POP_METRICS, metric) + seg('popScope', [['range', 'Selected period'], ['all', 'All time']], scope) + '</div><div class="faint small" id="popHint" style="margin-top:10px"></div></div>' +
      card({ title: 'Ranking', bodyId: listId, h: 400 });
    function hint() {
      var h = {
        plays: 'Total plays. A title watched 100 times by one person ranks the same as one watched once by 100 people — compare the viewers column.',
        watch: 'Total time actually spent watching (pauses excluded).',
        viewers: 'Distinct users who played it at least once.',
        completion: 'Share of plays that reached the end (minimum 2 plays).',
        rewatch: 'Completed re-watches by the same user (each user\'s second and later complete viewings).',
        abandoned: 'Users who started it but never finished it within the period.',
      }[metric];
      byId('popHint').textContent = h;
    }
    function draw() {
      hint();
      subtitle(scope === 'all' ? 'All time' : computeRange(state.range).label);
      fill(listId, skeleton(400));
      var p = scope === 'all' ? { from: 0, tz: -new Date().getTimezoneOffset() } : rangeParams();
      p.kind = kind; p.metric = metric; p.limit = 50;
      load(alive, api('top', p), function (rows) {
        var noImg = kind === 'genres' || kind === 'actors' || kind === 'directors';
        if (!rows.length) { fill(listId, empty('Nothing to rank yet', metric === 'completion' ? 'Completion needs at least two plays per title.' : 'Rankings appear once playback has been recorded.', 'flame')); return; }
        var valueOf = function (r) { return metric === 'watch' ? r.seconds : metric === 'viewers' ? r.viewers : metric === 'completion' ? r.completionRate : metric === 'rewatch' || metric === 'abandoned' ? r.score : r.plays; };
        var fmtV = function (v) { return metric === 'watch' ? fmtHours(v) : metric === 'completion' ? fmtPct(v, 0) : fmtNum(v); };
        var unit = { plays: 'plays', watch: 'watched', viewers: 'viewers', completion: 'completed', rewatch: 'rewatches', abandoned: 'abandoned' }[metric];
        var sub = function (r) {
          var bits = [];
          if (!noImg) { var tt = itemTitle(r); if (tt.s) bits.push(tt.s); }
          if (metric !== 'plays') bits.push(fmtNum(r.plays) + ' plays');
          if (metric !== 'viewers' && metric !== 'rewatch' && metric !== 'abandoned') bits.push(fmtNum(r.viewers) + ' viewer' + (r.viewers === 1 ? '' : 's'));
          if (metric === 'abandoned' && r.avgProgress != null) bits.push('avg. ' + fmtPct(r.avgProgress, 0) + ' watched');
          return bits.join(' · ');
        };
        fill(listId, rankList(rows, valueOf, sub, { noImage: noImg, fmt: fmtV, unit: function () { return unit; }, color: metric === 'abandoned' ? 'var(--s2)' : 'var(--s1)' }));
        if (noImg) byId(listId).querySelector('.rank-list').setAttribute('data-noclick', '');
      }, listId);
    }
    onSeg('popKind', function (v) { kind = v; lsSet('popKind', v); draw(); });
    onSeg('popMetric', function (v) { metric = v; lsSet('popMetric', v); draw(); });
    onSeg('popScope', function (v) { scope = v; draw(); });
    draw();
  }

  // ---------------------------------------------------------------- Activity
  var KIND_INFO = {
    playback_started: { icon: 'play', cls: 'start', verb: 'started watching' },
    playback_completed: { icon: 'check', cls: 'done', verb: 'finished' },
    playback_stopped: { icon: 'stop', cls: '', verb: 'stopped watching' },
    item_added: { icon: 'plus', cls: 'added', verb: 'added to the library' },
    user_active: { icon: 'user', cls: 'user', verb: 'became active' },
  };
  function pageActivity(root, _, alive) {
    subtitle(computeRange(state.range).label);
    var f = { userId: '', kind: '', type: '' };
    var listId = nid();
    root.innerHTML = '<div class="card"><div class="filters"><select id="aUser" aria-label="User"><option value="">All users</option></select>' +
      '<select id="aKind" aria-label="Activity type"><option value="">All activity</option><option value="playback_started">Playback started</option><option value="playback_completed">Completed</option><option value="playback_stopped">Stopped</option><option value="item_added">Added to library</option><option value="user_active">User active</option></select>' +
      '<select id="aType" aria-label="Media type"><option value="">All media</option><option value="Movie">Movies</option><option value="Episode">TV episodes</option><option value="Audio">Music</option><option value="Series">Series</option><option value="MusicAlbum">Albums</option></select></div></div>' +
      card({ title: 'Activity feed', bodyId: listId, h: 400 });
    api('users', rangeParams({ from: 0 })).then(function (users) {
      var sel = byId('aUser');
      if (sel) users.forEach(function (u) { var o = document.createElement('option'); o.value = u.id; o.textContent = u.name; sel.appendChild(o); });
    }).catch(function () { /* filter list is optional */ });
    var items = [], next = null;
    function draw(reset) {
      if (reset) { items = []; next = null; fill(listId, skeleton(400)); }
      var p = rangeParams({ limit: 50, userId: f.userId, kind: f.kind, type: f.type, before: next });
      load(alive, api('activity', p), function (d) {
        items = items.concat(d.items);
        next = d.next;
        if (!items.length) { fill(listId, empty('No activity', 'Nothing matches these filters in this period.', 'activity')); return; }
        var html = '<div class="feed">', lastDay = '';
        items.forEach(function (a) {
          var day = dt(a.ts).toLocaleDateString(undefined, { weekday: 'long', day: 'numeric', month: 'long' });
          if (day !== lastDay) { html += '<div class="feed-day">' + esc(day) + '</div>'; lastDay = day; }
          var k = KIND_INFO[a.kind] || { icon: 'activity', cls: '', verb: a.kind };
          var text;
          if (a.kind === 'item_added') text = '<b>' + esc(a.title || 'New item') + '</b> was ' + k.verb;
          else if (a.kind === 'user_active') text = '<b>' + esc(a.userName || a.title || 'A user') + '</b> ' + k.verb;
          else text = '<b>' + esc(a.userName || 'Someone') + '</b> ' + k.verb + ' <b>' + esc(a.title || 'something') + '</b>';
          var det = a.detail || {};
          var sub = [];
          if (a.itemType) sub.push(typeLabel(a.itemType));
          if (det.playSeconds) sub.push(fmtDur(det.playSeconds) + ' watched');
          if (det.progressPct != null && a.kind === 'playback_stopped') sub.push(fmtPct(det.progressPct, 0) + ' through');
          if (det.device || det.client) sub.push([det.client, det.device].filter(Boolean).join(' · '));
          if (det.library) sub.push(det.library);
          html += '<button class="feed-item" data-a="' + a.id + '"><span class="feed-icon ' + k.cls + '">' + icon(k.icon, 'sm') + '</span><span class="feed-text"><div class="t">' + text + '</div><div class="s">' + esc(sub.join(' · ')) + '</div></span><span class="feed-time">' + esc(fmtTime(a.ts)) + '</span></button>';
        });
        html += '</div>' + (next ? '<div style="text-align:center;margin-top:12px"><button class="btn" id="aMore">Load more</button></div>' : '');
        fill(listId, html);
        var itemsById = {};
        items.forEach(function (a) { itemsById[a.id] = a; });
        document.querySelectorAll('#' + listId + ' .feed-item').forEach(function (b) {
          b.addEventListener('click', function () {
            var a = itemsById[b.getAttribute('data-a')];
            if (a.sessionId) showSession(a.sessionId);
            else if (a.itemId) showItem(a.seriesId && a.itemType === 'Episode' ? a.seriesId : a.itemId);
            else if (a.userId) navigate('users/' + a.userId);
          });
        });
        var more = byId('aMore');
        if (more) more.addEventListener('click', function () { more.disabled = true; draw(false); });
      }, listId);
    }
    ['aUser', 'aKind', 'aType'].forEach(function (idn, i) {
      byId(idn).addEventListener('change', function (e) { f[['userId', 'kind', 'type'][i]] = e.target.value; draw(true); });
    });
    draw(true);
  }

  // ---------------------------------------------------------------- Export
  function pageExport(root, _, alive) {
    var r = computeRange(state.range);
    subtitle('Exports use the selected period: ' + r.label);
    var sets = [
      ['users', 'User statistics', 'Per-user plays, watch time, sessions, favourites.', 'users'],
      ['history', 'Playback history', 'Every recorded session with device, method and progress.', 'clock'],
      ['popular', 'Popular content', 'Top movies, shows, episodes, music, genres and people.', 'flame'],
      ['library', 'Library statistics', 'The full indexed catalogue with technical metadata (current state).', 'library'],
      ['growth', 'Library growth', 'Items added per month and daily snapshot totals.', 'chart'],
      ['activity', 'Activity feed', 'Starts, completions, additions and user activity.', 'activity'],
    ];
    root.innerHTML = '<div class="card"><div class="filters"><label class="small muted" for="exUser">Scope</label><select id="exUser"><option value="">All users</option></select>' +
      '<label class="check small"><input type="checkbox" id="exAnon"> Anonymise usernames</label><span class="faint small" id="exAnonNote"></span></div></div>' +
      '<div class="grid g-3">' + sets.map(function (s) {
        return '<section class="card export-card"><div class="card-head" style="margin:0"><div><h2>' + icon(s[3], 'sm') + ' ' + esc(s[1]) + '</h2><div class="hint">' + esc(s[2]) + '</div></div></div><div class="actions"><button class="btn sm" data-ds="' + s[0] + '" data-f="csv">' + icon('download', 'sm') + 'CSV</button><button class="btn sm" data-ds="' + s[0] + '" data-f="json">' + icon('download', 'sm') + 'JSON</button></div></section>';
      }).join('') + '</div>' +
      '<div class="grid g-2">' + card({ title: 'Complete analytics report', hint: 'Everything above in one file. CSV downloads as a ZIP of tables.', body: '<div class="actions"><button class="btn primary" data-ds="report" data-f="json">' + icon('download', 'sm') + 'Report (JSON)</button><button class="btn" data-ds="report" data-f="csv">' + icon('download', 'sm') + 'Report (CSV / ZIP)</button></div>' }) +
      card({ title: 'Database backup', hint: 'A consistent copy of the SQLite database, including all raw history. Not anonymised.', body: '<div class="actions"><button class="btn" id="exDb">' + icon('database', 'sm') + 'Download database</button></div>' }) + '</div>';
    api('users', rangeParams({ from: 0 })).then(function (users) {
      var sel = byId('exUser');
      if (sel) users.forEach(function (u) { var o = document.createElement('option'); o.value = u.id; o.textContent = u.name; sel.appendChild(o); });
    }).catch(function () { /* optional */ });
    api('settings').then(function (s) {
      if (s.settings.anonymiseExports && alive()) {
        var c = byId('exAnon');
        c.checked = true; c.disabled = true;
        byId('exAnonNote').textContent = 'Always on (set in Settings)';
      }
    }).catch(function () { /* optional */ });
    root.querySelectorAll('button[data-ds]').forEach(function (b) {
      b.addEventListener('click', function () {
        var p = rangeParams({ dataset: b.getAttribute('data-ds'), format: b.getAttribute('data-f'), userId: byId('exUser').value, anonymise: byId('exAnon').checked ? '1' : '' });
        download('export', p);
      });
    });
    byId('exDb').addEventListener('click', function () { download('backup'); });
  }

  // ---------------------------------------------------------------- Settings
  // Settings → Maintenance: each task runs in the background on the server and reports progress.
  var TASKS = [
    { id: 'scan', icon: 'refresh', label: 'Scan library', desc: 'Re-index every library item and record today’s growth snapshot.', run: 'Scan', last: 'Last scan' },
    { id: 'maintenance', icon: 'settings', label: 'Run maintenance', desc: 'Apply your retention settings and rebuild long-term totals. Also runs every night.', run: 'Run', last: 'Last run' },
    { id: 'vacuum', icon: 'database', label: 'Compact database', desc: 'Run maintenance, then shrink the database file to free disk space.', run: 'Compact', last: 'Last run' },
    { id: 'rebuild', icon: 'chart', label: 'Rebuild aggregates', desc: 'Recalculate long-term chart totals from the recorded playback history.', run: 'Rebuild' },
    { id: 'tmdb', icon: 'missing', label: 'Check missing content', desc: 'Look up every series and movie on TMDb again for the Missing page.', run: 'Check', last: 'Last checked', needsKey: true },
    { id: 'export', icon: 'download', label: 'Export database', desc: 'Download a consistent copy of the SQLite database as a backup.', run: 'Download' },
  ];
  var taskWasRunning = {};

  function taskList(hasKey) {
    return '<div class="task-list">' + TASKS.filter(function (t) { return !t.needsKey || hasKey; }).map(function (t) {
      return '<div class="task" data-task="' + t.id + '"><span class="task-ic">' + icon(t.icon, 'sm') + '</span><div class="task-main"><div class="lbl">' + esc(t.label) + '</div><div class="desc">' + esc(t.desc) + '</div>' +
        '<div class="task-status" id="ts-' + t.id + '"></div></div><button type="button" class="btn sm" data-run="' + t.id + '">' + esc(t.run) + '</button></div>';
    }).join('') + '</div>';
  }

  function renderTask(t, s, lastAt) {
    var el = byId('ts-' + t.id), btn = document.querySelector('.ms-root button[data-run="' + t.id + '"]');
    if (!el || !btn) return;
    if (s && s.running) {
      var pct = s.progress == null ? null : Math.max(2, Math.min(100, Math.round(s.progress * 100)));
      el.innerHTML = '<div class="task-bar' + (pct == null ? ' indet' : '') + '" role="progressbar" aria-label="' + esc(t.label) + '"' + (pct == null ? '' : ' aria-valuenow="' + pct + '" aria-valuemin="0" aria-valuemax="100"') + '><i' + (pct == null ? '' : ' style="width:' + pct + '%"') + '></i></div>' +
        '<div class="task-line">' + esc(s.step || 'Working') + (pct == null ? '…' : ' · ' + pct + '%') + '</div>';
      btn.disabled = true;
      btn.textContent = 'Running…';
      return;
    }
    btn.disabled = false;
    btn.textContent = t.run;
    if (s && s.error) el.innerHTML = '<div class="task-line bad">' + icon('alert', 'sm') + esc(s.error) + '</div>';
    else if (s && s.message) el.innerHTML = '<div class="task-line good">' + icon('check', 'sm') + esc(s.message) + '</div>';
    else el.innerHTML = t.last && lastAt ? '<div class="task-line">' + esc(t.last + ' ' + fmtRel(lastAt).replace(/^Just now$/, 'just now')) + '</div>' : '';
  }

  function bindTasks(alive) {
    var poll = function () {
      if (!alive()) return;
      api('tasks').then(function (st) {
        if (!alive()) return;
        var any = false;
        TASKS.forEach(function (t) {
          if (t.id === 'export') return;
          var s = st[t.id];
          var lastAt = t.id === 'scan' ? st.lastScanAt : t.id === 'tmdb' ? s && s.finishedAt : st.lastMaintenanceAt;
          renderTask(t, s, t.id === 'rebuild' ? null : lastAt);
          if (s && s.running) any = true;
          if (taskWasRunning[t.id] && s && !s.running) {
            if (s.error) toast(t.label + ' failed: ' + s.error, true); else toast(t.label + ' finished');
          }
          taskWasRunning[t.id] = !!(s && s.running);
        });
        if (any) pageTimers.push(setTimeout(poll, 1000));
      }).catch(function () { /* the next click or visit retries */ });
    };
    document.querySelectorAll('.ms-root button[data-run]').forEach(function (b) {
      b.addEventListener('click', function () {
        var id = b.getAttribute('data-run');
        if (id === 'export') { download('backup'); return; }
        b.disabled = true;
        api('task', null, 'POST', { name: id }).then(function () { taskWasRunning[id] = true; poll(); }).catch(function (e) { toast(e.message, true); b.disabled = false; });
      });
    });
    poll();
  }

  function pageSettings(root, _, alive) {
    subtitle('Collection, privacy, retention and database');
    root.innerHTML = skeleton(500);
    load(alive, Promise.all([api('settings'), api('status')]), function (res) {
      var d = res[0], st = res[1], s = d.settings;
      var num = function (k, label, desc, unit, min, max) {
        return '<div class="field"><div><div class="lbl">' + esc(label) + '</div><div class="desc">' + desc + '</div></div><div class="ctl"><input type="number" data-k="' + k + '" value="' + s[k] + '" min="' + min + '" max="' + max + '" step="1" aria-label="' + esc(label) + '"><span class="unit">' + esc(unit) + '</span></div></div>';
      };
      var sw = function (k, label, desc) {
        return '<div class="field"><div><div class="lbl">' + esc(label) + '</div><div class="desc">' + desc + '</div></div><div class="ctl"><label class="switch"><input type="checkbox" data-k="' + k + '"' + (s[k] ? ' checked' : '') + ' aria-label="' + esc(label) + '"><span></span></label></div></div>';
      };
      var chips = function (k, list) {
        return '<div class="chips" data-list="' + k + '">' + (list.length ? list.map(function (x) {
          var on = s[k].indexOf(x.id) >= 0;
          return '<label class="chip' + (on ? ' on' : '') + '"><input type="checkbox" value="' + esc(x.id) + '"' + (on ? ' checked' : '') + '>' + (on ? icon('x', 'sm') : '') + esc(x.name) + '</label>';
        }).join('') : '<span class="faint small">None found</span>') + '</div>';
      };
      var data = st.data || {}, cnt = st.counts || {}, db = st.database || {};
      root.innerHTML =
        (st.collectionEnabled ? '' : '<div class="notice warn">' + icon('pause', 'sm') + '<div>Analytics collection is currently <b>paused</b>. Existing data is kept.</div></div>') +
        '<div class="grid g-21"><div style="display:flex;flex-direction:column;gap:18px">' +
        card({ title: 'Data collection', body: '<div class="form">' + sw('collectionEnabled', 'Collect analytics', 'Record playback sessions, library changes and user activity.') +
          num('progressPersistIntervalSeconds', 'Progress save interval', 'How often in-progress playback is written to the database. Events are always processed in memory.', 'seconds', 10, 600) +
          num('sessionTimeoutMinutes', 'Session timeout', 'A session with no events for this long is closed (handles clients that never send "stopped").', 'minutes', 2, 240) +
          num('minimumPlaySeconds', 'Minimum play time', 'Shorter sessions are discarded as accidental or previews.', 'seconds', 0, 600) +
          num('completionThresholdPercent', 'Completion threshold', 'Playback ending at or beyond this point counts as completed.', '%', 50, 100) +
          sw('collectDeviceInfo', 'Collect device & client information', 'Store client app, version and device name for each session.') +
          num('librarySnapshotIntervalHours', 'Library snapshot frequency', 'How often the library is re-indexed and a growth snapshot recorded.', 'hours', 1, 168) + '</div>' }) +
        card({ title: 'Retention', hint: 'Set to 0 to keep forever. Data is only ever removed according to these settings.', body: '<div class="form">' +
          num('sessionRetentionDays', 'Detailed playback history', 'Raw sessions older than this are removed during nightly maintenance. Totals and charts are preserved via long-term hourly aggregates.', 'days', 0, 36500) +
          num('activityRetentionDays', 'Activity feed', 'Activity feed entries older than this are removed.', 'days', 0, 36500) +
          num('snapshotRetentionDays', 'Library snapshots', 'Daily library snapshots older than this are removed.', 'days', 0, 36500) + '</div>' }) +
        card({ title: 'Privacy', body: '<div class="form"><div><div class="lbl" style="font-weight:550">Exclude users</div><div class="desc muted small" style="margin:2px 0 10px">Excluded users are not tracked and are hidden from all statistics.</div>' + chips('excludedUserIds', d.users) + '</div>' +
          '<div><div class="lbl" style="font-weight:550">Exclude libraries</div><div class="desc muted small" style="margin:2px 0 10px">Playback from excluded libraries is not tracked and their items are not indexed.</div>' + chips('excludedLibraryIds', d.libraries) + '</div>' +
          sw('anonymiseExports', 'Always anonymise exports', 'Replace usernames, user ids and device names with pseudonyms in every export.') + '</div>' }) +
        card({ title: 'Missing content', body: '<div class="form"><div class="field" style="grid-template-columns:minmax(0,1fr)"><div><div class="lbl">TMDb API key</div><div class="desc">Optional. Used only by <b>Missing → Movie collections</b> to look up which films are in each collection you own part of. Get a free key at themoviedb.org → Settings → API (the v3 key or the read access token both work). Leave empty and MediaStats never contacts TMDb. Missing TV episodes come from your server and need no key.</div></div>' +
          '<div class="ctl" style="justify-content:flex-start;gap:8px"><input type="text" data-k="tmdbApiKey" value="" autocomplete="off" spellcheck="false" placeholder="' + (d.tmdbApiKeySet ? 'Key saved. Type a new one to replace it' : 'Paste your TMDb API key') + '" style="flex:1;min-width:0" aria-label="TMDb API key">' +
          (d.tmdbApiKeySet ? '<button class="btn sm" id="tmdbClear" type="button">' + icon('x', 'sm') + 'Remove key</button>' : '') + '</div></div></div>' }) +
        '<div class="actions" style="position:sticky;bottom:12px;z-index:5"><button class="btn primary" id="saveBtn">Save settings</button><span class="muted small" id="saveState"></span></div>' +
        '</div><div style="display:flex;flex-direction:column;gap:18px">' +
        card({ title: 'Database', body: '<dl class="kv"><dt>Location</dt><dd>' + esc(db.path) + '</dd><dt>Size</dt><dd>' + esc(fmtBytes(db.sizeBytes)) + '</dd><dt>Engine</dt><dd>' + esc(db.provider) + '</dd><dt>Schema</dt><dd>v' + esc(db.schemaVersion) + '</dd>' +
          '<dt>Playback sessions</dt><dd>' + fmtNum(cnt.sessions) + (cnt.activeSessions ? ' (' + fmtNum(cnt.activeSessions) + ' in progress)' : '') + '</dd><dt>Activity entries</dt><dd>' + fmtNum(cnt.activity) + '</dd><dt>Library items</dt><dd>' + fmtNum(cnt.libraryItems) + '</dd><dt>Snapshots</dt><dd>' + fmtNum(cnt.snapshots) + ' days</dd>' +
          '<dt>Collecting since</dt><dd>' + esc(fmtDate(data.collectionStartedAt)) + '</dd><dt>Last playback recorded</dt><dd>' + esc(fmtRel(data.lastCollectionAt)) + '</dd><dt>Last library scan</dt><dd>' + esc(fmtRel(data.lastLibraryScanAt)) + '</dd><dt>Last maintenance</dt><dd>' + esc(fmtRel(cnt.lastMaintenanceAt)) + '</dd></dl>' +
          '<div class="field" style="margin-top:16px;border-top:1px solid var(--border);padding-top:16px;grid-template-columns:minmax(0,1fr)"><div><div class="lbl">Database directory</div><div class="desc">Leave empty for the default (' + esc(d.defaultDatabaseDirectory) + '). Takes effect after a server restart; existing data is not moved.</div></div><div class="ctl" style="justify-content:flex-start"><input type="text" data-k="databaseDirectory" value="' + esc(s.databaseDirectory || '') + '" placeholder="Default" style="width:100%"></div></div>' }) +
        card({ title: 'Maintenance', body: taskList(d.tmdbApiKeySet) }) +
        card({ title: 'Clear historical data', cls: '', body: '<p class="muted small" style="margin-top:0">Permanently deletes all recorded playback sessions, activity, aggregates and snapshots. The library index is kept. This cannot be undone — export a backup first.</p><button class="btn danger" id="clearBtn">' + icon('trash', 'sm') + 'Clear all history…</button>' }) +
        '</div></div>';

      root.querySelectorAll('.chips').forEach(function (g) {
        g.addEventListener('change', function (e) {
          var l = e.target.closest('label');
          l.classList.toggle('on', e.target.checked);
          var x = l.querySelector('svg');
          if (e.target.checked && !x) l.insertAdjacentHTML('afterbegin', icon('x', 'sm')); else if (!e.target.checked && x) x.remove();
        });
      });
      byId('saveBtn').addEventListener('click', function () {
        var body = {};
        root.querySelectorAll('[data-k]').forEach(function (i) {
          var k = i.getAttribute('data-k');
          if (i.type === 'checkbox') body[k] = i.checked;
          else if (i.type === 'number') { var v = parseInt(i.value, 10); body[k] = isNaN(v) ? 0 : Math.max(0, v); }
          else body[k] = i.value.trim();
        });
        root.querySelectorAll('[data-list]').forEach(function (g) {
          body[g.getAttribute('data-list')] = Array.prototype.map.call(g.querySelectorAll('input:checked'), function (i) { return i.value; });
        });
        var stEl = byId('saveState');
        stEl.textContent = 'Saving…';
        api('settings', null, 'POST', body).then(function (r) {
          stEl.textContent = 'Saved';
          toast('Settings saved');
          if (r.settings.databaseDirectory !== (s.databaseDirectory || '')) toast('Database directory changes apply after the server restarts');
          state.status = null;
          setTimeout(route, 600);
        }).catch(function (e) { stEl.textContent = ''; toast(e.message, true); });
      });
      bindTasks(alive);
      if (byId('tmdbClear')) byId('tmdbClear').addEventListener('click', function () {
        api('settings', null, 'POST', { tmdbApiKey: null }).then(function () { toast('TMDb API key removed'); route(); }).catch(function (e) { toast(e.message, true); });
      });
      byId('clearBtn').addEventListener('click', function () {
        openDrawer('Clear all history', '<p>This permanently deletes <b>' + fmtNum(cnt.sessions) + '</b> playback sessions and all activity, aggregates and snapshots.</p><p class="muted small">Type <b>DELETE</b> to confirm.</p><input type="text" id="clearConfirm" autocomplete="off" aria-label="Type DELETE to confirm"><div class="actions"><button class="btn danger solid" id="clearGo" disabled>' + icon('trash', 'sm') + 'Delete everything</button><button class="btn" id="clearCancel">Cancel</button></div>');
        var inp = byId('clearConfirm'), go = byId('clearGo');
        inp.focus();
        inp.addEventListener('input', function () { go.disabled = inp.value !== 'DELETE'; });
        byId('clearCancel').addEventListener('click', closeDrawer);
        go.addEventListener('click', function () {
          go.disabled = true;
          api('clear', null, 'POST', { confirm: inp.value }).then(function () { closeDrawer(); toast('All history cleared'); route(); }).catch(function (e) { toast(e.message, true); go.disabled = false; });
        });
      });
    });
  }

  // ------------------------------------------------------------------ mounting inside the server UI
  function byId(id) {
    var r = state.rootEl;
    var n = r ? r.querySelector('#' + (window.CSS && CSS.escape ? CSS.escape(id) : id)) : null;
    return n || document.getElementById(id);
  }

  function luminance(color) {
    var m = (color || '').match(/[\d.]+/g);
    if (!m || m.length < 3 || (m.length > 3 && +m[3] < 0.5)) return null; // transparent: keep looking
    return 0.299 * m[0] + 0.587 * m[1] + 0.114 * m[2];
  }

  /** Light or dark, taken from the server page's own background so the dashboard matches the active theme. */
  function detectTheme(el) {
    for (var n = el; n && n.nodeType === 1; n = n.parentElement) {
      var l = luminance(getComputedStyle(n).backgroundColor);
      if (l != null) return l < 140 ? 'dark' : 'light';
    }
    var lb = luminance(getComputedStyle(document.documentElement).backgroundColor);
    return lb != null && lb >= 140 ? 'light' : 'dark';
  }

  /** First opaque background behind the dashboard, so the sticky header blends with the server page. */
  function hostBackground(el) {
    for (var n = el; n && n.nodeType === 1; n = n.parentElement) {
      var c = getComputedStyle(n).backgroundColor;
      if (luminance(c) != null) return c;
    }
    return null;
  }

  /**
   * Offset for the sticky header. If the page scrolls inside its own container, stick to its top;
   * if the document scrolls, stick just below the server's fixed top bar (.skinHeader).
   */
  function stickyTop(el) {
    for (var n = el.parentElement; n && n !== document.body && n !== document.documentElement; n = n.parentElement) {
      var oy = getComputedStyle(n).overflowY;
      if ((oy === 'auto' || oy === 'scroll') && n.scrollHeight > n.clientHeight) return 0;
    }
    var header = document.querySelector('.skinHeader');
    if (!header) return 0;
    var pos = getComputedStyle(header).position;
    return pos === 'fixed' || pos === 'sticky' ? Math.max(0, Math.round(header.getBoundingClientRect().bottom)) : 0;
  }

  /** Normalises any CSS colour to [r, g, b, a] using the browser's own parser. */
  function rgba(color) {
    if (!color) return null;
    var probe = document.createElement('span');
    probe.style.color = color;
    if (!probe.style.color) return null;
    document.body.appendChild(probe);
    var m = (getComputedStyle(probe).color || '').match(/[\d.]+/g);
    probe.remove();
    return m && m.length >= 3 ? [+m[0], +m[1], +m[2], m.length > 3 ? +m[3] : 1] : null;
  }

  /** A usable accent is opaque and clearly coloured (not a grey surface or text colour). */
  function usableAccent(color) {
    var c = rgba(color);
    return !!c && c[3] > 0.6 && Math.max(c[0], c[1], c[2]) - Math.min(c[0], c[1], c[2]) > 40;
  }

  /**
   * The server's accent colour, read from what the active theme actually renders: theme variables first,
   * then the background of a primary ("submit") button, then the selected navigation item.
   */
  function hostAccent() {
    var rootStyle = getComputedStyle(document.documentElement);
    var vars = ['--theme-primary-color', '--theme-accent-color', '--primary-color', '--accent-color'];
    for (var i = 0; i < vars.length; i++) {
      var v = rootStyle.getPropertyValue(vars[i]).trim();
      if (usableAccent(v)) return v;
    }
    var btn = document.createElement('button');
    btn.className = 'raised button-submit block emby-button';
    btn.type = 'button';
    btn.textContent = 'x';
    btn.style.cssText = 'position:absolute;left:-9999px;top:0;visibility:hidden';
    (state.rootEl && state.rootEl.parentElement || document.body).appendChild(btn);
    var bg = getComputedStyle(btn).backgroundColor;
    btn.remove();
    if (usableAccent(bg)) return bg;
    var sel = document.querySelector('.navMenuOption-selected, .sidebarLink.selected, .emby-tab-button-active');
    if (sel) {
      var cs = getComputedStyle(sel);
      if (usableAccent(cs.backgroundColor)) return cs.backgroundColor;
      if (usableAccent(cs.color)) return cs.color;
    }
    return null;
  }

  /** Applies the server's background and accent to the dashboard and its overlay layer. */
  function applyHostStyle() {
    var r = state.rootEl;
    if (!r) return;
    var accent = hostAccent();
    var c = accent ? rgba(accent) : null;
    var onAccent = c && (0.299 * c[0] + 0.587 * c[1] + 0.114 * c[2]) > 165 ? '#111' : '#fff';
    [r, document.getElementById('ms-layer')].forEach(function (el) {
      if (!el) return;
      if (accent) {
        el.style.setProperty('--accent', accent);
        el.style.setProperty('--accent-soft', 'color-mix(in srgb, ' + accent + ' 16%, transparent)');
        el.style.setProperty('--on-accent', onAccent);
      } else {
        ['--accent', '--accent-soft', '--on-accent'].forEach(function (p) { el.style.removeProperty(p); });
      }
    });
  }

  function layoutSticky() {
    var r = state.rootEl;
    if (!r) return;
    var bg = hostBackground(r.parentElement);
    var layer = document.getElementById('ms-layer');
    [r, layer].forEach(function (el) {
      if (!el) return;
      if (bg) { el.style.setProperty('--host-bg', bg); el.setAttribute('data-host-bg', ''); } else { el.removeAttribute('data-host-bg'); }
    });
  }
  window.addEventListener('resize', layoutSticky);

  /** Overlays (drawer, tooltip, toast) live in one body-level layer so page transforms cannot clip them. */
  function ensureLayer(theme) {
    var layer = document.getElementById('ms-layer');
    if (!layer) {
      layer = document.createElement('div');
      layer.id = 'ms-layer';
      layer.className = 'ms-root ms-layer';
      layer.innerHTML = '<div class="drawer" id="ms-drawer" role="dialog" aria-modal="true" aria-labelledby="ms-drawerTitle" hidden><div class="drawer-panel"><div class="drawer-head"><h2 id="ms-drawerTitle"></h2><button class="icon-btn" id="ms-drawerClose" aria-label="Close">' + icon('x') + '</button></div><div class="drawer-body" id="ms-drawerBody"></div></div></div>' +
        '<div class="tooltip" id="ms-tooltip" role="status" aria-live="polite" hidden></div><div class="toast" id="ms-toast" role="status" aria-live="polite" hidden></div>';
      document.body.appendChild(layer);
      layer.querySelector('#ms-drawer').addEventListener('click', function (e) { if (e.target.id === 'ms-drawer') closeDrawer(); });
      layer.querySelector('#ms-drawerClose').addEventListener('click', closeDrawer);
    }
    layer.setAttribute('data-theme', theme);
  }

  var SHELL =
    '<div class="ms-sticky" id="msSticky"><div class="ms-head"><div class="ms-title"><span class="brand-mark" aria-hidden="true">' + icon('chart') + '</span><div style="min-width:0"><h1 id="pageTitle">Overview</h1><div class="subtitle" id="pageSubtitle"></div></div></div>' +
    '<div class="topbar-actions"><span class="live-pill" id="livePill"></span><div class="range" id="rangeControl"></div><button class="icon-btn" id="refreshBtn" title="Refresh" aria-label="Refresh">' + icon('refresh') + '</button></div></div>' +
    '<nav class="tabs" id="nav" aria-label="MediaStats sections"></nav></div><div class="notice-area" id="notices"></div><div class="content" id="content" tabindex="-1"></div><div class="ms-foot" id="msFoot"></div>';

  /**
   * Renders the dashboard into `container` (an element of the server's plugin page). Safe to call
   * again when the server re-shows a cached page: it refreshes instead of re-creating.
   */
  function mount(container, apiClient) {
    if (!container) return;
    state.host = apiClient || window.ApiClient || null;
    var root = null;
    for (var i = 0; i < container.children.length; i++) if (container.children[i].classList.contains('ms-root')) root = container.children[i];
    var theme = detectTheme(container);
    if (!root) {
      root = document.createElement('div');
      root.className = 'ms-root';
      root.innerHTML = SHELL;
      container.appendChild(root);
      root.querySelector('#nav').innerHTML = PAGES.filter(function (p) { return !p.sep; }).map(function (p) {
        return '<a href="#" data-go="' + p.id + '" data-id="' + p.id + '">' + icon(p.icon, 'sm') + '<span>' + esc(p.label) + '</span></a>';
      }).join('');
      root.querySelector('#refreshBtn').addEventListener('click', function () { route(); });
    }
    root.setAttribute('data-theme', theme);
    ensureLayer(theme);
    state.rootEl = root;
    layoutSticky();
    applyHostStyle();
    setTimeout(function () { layoutSticky(); applyHostStyle(); }, 300); // after the server finishes its page transition
    if (!state.path) { try { state.path = sessionStorage.getItem('mediastats.path') || 'overview'; } catch (e) { state.path = 'overview'; } }
    state.range = state.range || loadRange();
    renderRangeControl();
    if (!token()) { byId('content').innerHTML = card({ body: errorHtml({ status: 401 }) }); return; }
    api('status').then(function (st) {
      state.status = st;
      updateFoot(st.trackingNow);
      byId('notices').innerHTML = st.collectionEnabled ? '' : '<div class="notice warn">' + icon('pause', 'sm') + '<div>Analytics collection is paused. <a href="#" data-go="settings">Open settings</a></div></div>';
      route();
    }).catch(function (e) {
      byId('content').innerHTML = card({ body: errorHtml(e) });
    });
  }

  /** Called when the server destroys the page: stop timers and release the DOM reference. */
  function unmount() {
    clearTimers();
    closeDrawer();
    navToken++;
    state.rootEl = null;
  }

  // In-dashboard links (<a data-go="...">) navigate without touching the server's own URL routing.
  document.addEventListener('click', function (e) {
    var a = e.target.closest && e.target.closest('[data-go]');
    if (!a || !a.closest('.ms-root')) return;
    e.preventDefault();
    closeDrawer();
    navigate(a.getAttribute('data-go'));
  });

  window.MediaStatsApp = { mount: mount, unmount: unmount, version: null };
})();
