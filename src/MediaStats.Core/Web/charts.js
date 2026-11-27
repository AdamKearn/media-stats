/* MediaStats charts: small dependency-free SVG/HTML chart kit.
 * Conventions: one y-axis per chart, recessive grid, 2px lines, 4px rounded bar ends anchored to the
 * baseline, 2px gaps between adjacent fills, hover tooltip on every mark, text in text inks only. */
(function (global) {
  'use strict';

  var NS = 'http://www.w3.org/2000/svg';
  var tip = null;
  var observers = new WeakMap();

  function esc(s) {
    return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) {
      return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
    });
  }

  function el(name, attrs, parent) {
    var n = document.createElementNS(NS, name);
    for (var k in attrs) if (attrs[k] != null) n.setAttribute(k, attrs[k]);
    if (parent) parent.appendChild(n);
    return n;
  }

  function tooltipEl() {
    if (!tip || !tip.isConnected) tip = document.getElementById('ms-tooltip');
    return tip;
  }

  function showTip(html, clientX, clientY) {
    var t = tooltipEl();
    t.innerHTML = html;
    t.hidden = false;
    var r = t.getBoundingClientRect();
    var x = clientX + 14, y = clientY + 14;
    if (x + r.width > window.innerWidth - 8) x = clientX - r.width - 14;
    if (y + r.height > window.innerHeight - 8) y = clientY - r.height - 14;
    t.style.left = Math.max(8, x) + 'px';
    t.style.top = Math.max(8, y) + 'px';
  }

  function hideTip() { var t = tooltipEl(); if (t) t.hidden = true; }

  function row(color, label, value, dashed) {
    var sw = color ? (dashed ? '<i style="background:none;border-top:2px dashed ' + color + ';height:0;width:10px;border-radius:0"></i>' : '<i style="background:' + color + '"></i>') : '';
    return '<div class="tt-r"><span>' + sw + esc(label) + '</span><b>' + esc(value) + '</b></div>';
  }

  /** Rounded "nice" axis maximum and ticks. */
  function niceTicks(max, count) {
    count = count || 4;
    if (!(max > 0)) return { max: 1, ticks: [0, 1] };
    var raw = max / count;
    var mag = Math.pow(10, Math.floor(Math.log10(raw)));
    var steps = [1, 2, 2.5, 5, 10];
    var step = mag;
    for (var i = 0; i < steps.length; i++) { if (raw <= steps[i] * mag) { step = steps[i] * mag; break; } }
    var top = Math.ceil(max / step) * step;
    var ticks = [];
    for (var v = 0; v <= top + step / 1000; v += step) ticks.push(v);
    return { max: top, ticks: ticks };
  }

  /** Re-render on container resize (debounced through rAF). */
  function responsive(container, render) {
    render();
    if (!global.ResizeObserver) return;
    var prev = observers.get(container);
    if (prev) prev.disconnect();
    var w = container.clientWidth, pending = false;
    var ro = new ResizeObserver(function () {
      if (pending || !container.isConnected) return;
      pending = true;
      requestAnimationFrame(function () {
        pending = false;
        if (Math.abs(container.clientWidth - w) > 2) { w = container.clientWidth; render(); }
      });
    });
    ro.observe(container);
    observers.set(container, ro);
  }

  function pathFor(points) {
    var d = '';
    for (var i = 0; i < points.length; i++) d += (i ? 'L' : 'M') + points[i][0].toFixed(1) + ',' + points[i][1].toFixed(1);
    return d;
  }

  /**
   * Line chart with crosshair tooltip.
   * opts: { labels: [..], series: [{ name, color, values, dashed, area }], fmt(v), xLabel(i), tipTitle(i), height }
   */
  function line(container, opts) {
    responsive(container, function () {
      container.innerHTML = '';
      var W = Math.max(280, container.clientWidth), H = opts.height || 240;
      var m = { t: 10, r: 12, b: 26, l: 46 };
      var n = opts.labels.length;
      var max = 0;
      opts.series.forEach(function (s) { s.values.forEach(function (v) { if (v > max) max = v; }); });
      var nt = niceTicks(max, 4);
      var svg = el('svg', { viewBox: '0 0 ' + W + ' ' + H, height: H, role: 'img', 'aria-label': opts.aria || 'Line chart' }, container);
      var iw = W - m.l - m.r, ih = H - m.t - m.b;
      var x = function (i) { return m.l + (n <= 1 ? iw / 2 : (i * iw) / (n - 1)); };
      var y = function (v) { return m.t + ih - (v / nt.max) * ih; };
      nt.ticks.forEach(function (t) {
        el('line', { x1: m.l, x2: W - m.r, y1: y(t), y2: y(t), class: t === 0 ? 'baseline' : 'grid-line' }, svg);
        var tx = el('text', { x: m.l - 8, y: y(t) + 4, 'text-anchor': 'end' }, svg);
        tx.textContent = opts.fmtAxis ? opts.fmtAxis(t) : opts.fmt(t);
      });
      var every = Math.max(1, Math.ceil(n / Math.max(2, Math.floor(iw / 78))));
      for (var i = 0; i < n; i += every) {
        var lx = el('text', { x: x(i), y: H - 6, 'text-anchor': n === 1 ? 'middle' : i === 0 ? 'start' : 'middle' }, svg);
        lx.textContent = opts.xLabel(i);
      }
      // Draw previous/dashed series first so the current period sits on top.
      opts.series.slice().sort(function (a, b) { return (b.dashed ? 1 : 0) - (a.dashed ? 1 : 0); }).forEach(function (s) {
        var pts = s.values.map(function (v, i2) { return [x(i2), y(v || 0)]; });
        if (s.area && pts.length > 1) {
          var id = 'g' + Math.random().toString(36).slice(2);
          var defs = el('defs', {}, svg);
          var g = el('linearGradient', { id: id, x1: 0, x2: 0, y1: 0, y2: 1 }, defs);
          el('stop', { offset: '0%', 'stop-color': s.color, 'stop-opacity': 0.22 }, g);
          el('stop', { offset: '100%', 'stop-color': s.color, 'stop-opacity': 0 }, g);
          el('path', { d: pathFor(pts) + 'L' + pts[pts.length - 1][0] + ',' + y(0) + 'L' + pts[0][0] + ',' + y(0) + 'Z', fill: 'url(#' + id + ')' }, svg);
        }
        el('path', { d: pathFor(pts), fill: 'none', stroke: s.color, 'stroke-width': 2, 'stroke-linejoin': 'round', 'stroke-linecap': 'round', 'stroke-dasharray': s.dashed ? '4 4' : null }, svg);
        if (n === 1) el('circle', { cx: pts[0][0], cy: pts[0][1], r: 4, fill: s.color }, svg);
      });
      var cross = el('line', { y1: m.t, y2: m.t + ih, class: 'crosshair', visibility: 'hidden' }, svg);
      var dots = opts.series.map(function (s) { return el('circle', { r: 4, fill: s.color, stroke: 'var(--surface)', 'stroke-width': 2, visibility: 'hidden' }, svg); });
      var hit = el('rect', { x: m.l, y: m.t, width: iw, height: ih, class: 'hit' }, svg);
      function move(ev) {
        var rect = svg.getBoundingClientRect();
        var px = ((ev.clientX - rect.left) / rect.width) * W;
        var i3 = n <= 1 ? 0 : Math.max(0, Math.min(n - 1, Math.round(((px - m.l) / iw) * (n - 1))));
        cross.setAttribute('x1', x(i3)); cross.setAttribute('x2', x(i3)); cross.setAttribute('visibility', 'visible');
        var html = '<div class="tt-h">' + esc(opts.tipTitle(i3)) + '</div>';
        opts.series.forEach(function (s, k) {
          var v = s.values[i3];
          dots[k].setAttribute('cx', x(i3)); dots[k].setAttribute('cy', y(v || 0)); dots[k].setAttribute('visibility', v == null ? 'hidden' : 'visible');
          html += row(s.color, s.tipName ? s.tipName(i3) : s.name, v == null ? '–' : opts.fmt(v), s.dashed);
        });
        showTip(html, ev.clientX, ev.clientY);
      }
      function leave() { cross.setAttribute('visibility', 'hidden'); dots.forEach(function (d) { d.setAttribute('visibility', 'hidden'); }); hideTip(); }
      hit.addEventListener('mousemove', move);
      hit.addEventListener('mouseleave', leave);
      hit.addEventListener('touchstart', function (e) { move(e.touches[0]); }, { passive: true });
      hit.addEventListener('touchend', leave);
    });
  }

  /** Vertical bars. opts: { labels, values, color, fmt, tip(i), height, xLabel(i), highlight: index }. */
  function bars(container, opts) {
    responsive(container, function () {
      container.innerHTML = '';
      var W = Math.max(240, container.clientWidth), H = opts.height || 180;
      var m = { t: 8, r: 4, b: 22, l: opts.noAxis ? 4 : 40 };
      var n = opts.values.length;
      var nt = niceTicks(Math.max.apply(null, opts.values.concat([0])), 3);
      var svg = el('svg', { viewBox: '0 0 ' + W + ' ' + H, height: H, role: 'img', 'aria-label': opts.aria || 'Bar chart' }, container);
      var iw = W - m.l - m.r, ih = H - m.t - m.b;
      var slot = iw / n, gap = Math.max(2, Math.min(8, slot * 0.25)), bw = Math.max(2, slot - gap);
      var y = function (v) { return m.t + ih - (v / nt.max) * ih; };
      if (!opts.noAxis) {
        nt.ticks.forEach(function (t) {
          el('line', { x1: m.l, x2: W - m.r, y1: y(t), y2: y(t), class: t === 0 ? 'baseline' : 'grid-line' }, svg);
          var tx = el('text', { x: m.l - 8, y: y(t) + 4, 'text-anchor': 'end' }, svg);
          tx.textContent = opts.fmtAxis ? opts.fmtAxis(t) : opts.fmt(t);
        });
      } else {
        el('line', { x1: m.l, x2: W - m.r, y1: y(0), y2: y(0), class: 'baseline' }, svg);
      }
      var every = Math.max(1, Math.ceil(n / Math.max(2, Math.floor(iw / 34))));
      var rects = [];
      opts.values.forEach(function (v, i) {
        var bx = m.l + i * slot + gap / 2, h = Math.max(v > 0 ? 2 : 0, y(0) - y(v));
        var r = Math.min(4, bw / 2, h);
        // Rounded data-end, square at the baseline.
        var top = y(0) - h;
        var d = 'M' + bx + ',' + y(0) + 'V' + (top + r) + 'Q' + bx + ',' + top + ' ' + (bx + r) + ',' + top + 'H' + (bx + bw - r) + 'Q' + (bx + bw) + ',' + top + ' ' + (bx + bw) + ',' + (top + r) + 'V' + y(0) + 'Z';
        var color = typeof opts.color === 'function' ? opts.color(i) : opts.color;
        var p = el('path', { d: h > 0 ? d : '', fill: color, class: 'bar' }, svg);
        rects.push(p);
        var hit = el('rect', { x: m.l + i * slot, y: m.t, width: slot, height: ih, class: 'hit' }, svg);
        var on = function (ev) { rects.forEach(function (q, k) { q.classList.toggle('dim', k !== i); }); showTip(opts.tip(i), ev.clientX, ev.clientY); };
        hit.addEventListener('mousemove', on);
        hit.addEventListener('touchstart', function (e) { on(e.touches[0]); }, { passive: true });
        hit.addEventListener('mouseleave', function () { rects.forEach(function (q) { q.classList.remove('dim'); }); hideTip(); });
        if (i % every === 0) {
          var lx = el('text', { x: bx + bw / 2, y: H - 6, 'text-anchor': 'middle' }, svg);
          lx.textContent = opts.xLabel ? opts.xLabel(i) : opts.labels[i];
        }
      });
    });
  }

  /** Stacked vertical bars. opts: { labels, series: [{name,color,values}], fmt, xLabel(i), tipTitle(i), height }. */
  function stacked(container, opts) {
    responsive(container, function () {
      container.innerHTML = '';
      var W = Math.max(240, container.clientWidth), H = opts.height || 200;
      var m = { t: 8, r: 4, b: 22, l: 40 };
      var n = opts.labels.length;
      var totals = opts.labels.map(function (_, i) { return opts.series.reduce(function (a, s) { return a + (s.values[i] || 0); }, 0); });
      var nt = niceTicks(Math.max.apply(null, totals.concat([0])), 3);
      var svg = el('svg', { viewBox: '0 0 ' + W + ' ' + H, height: H, role: 'img', 'aria-label': opts.aria || 'Stacked bar chart' }, container);
      var iw = W - m.l - m.r, ih = H - m.t - m.b;
      var slot = iw / Math.max(1, n), gap = Math.max(2, Math.min(8, slot * 0.25)), bw = Math.max(2, slot - gap);
      var y = function (v) { return m.t + ih - (v / nt.max) * ih; };
      nt.ticks.forEach(function (t) {
        el('line', { x1: m.l, x2: W - m.r, y1: y(t), y2: y(t), class: t === 0 ? 'baseline' : 'grid-line' }, svg);
        var tx = el('text', { x: m.l - 8, y: y(t) + 4, 'text-anchor': 'end' }, svg);
        tx.textContent = opts.fmt(t);
      });
      var every = Math.max(1, Math.ceil(n / Math.max(2, Math.floor(iw / 60))));
      for (var i = 0; i < n; i++) {
        (function (i) {
          var bx = m.l + i * slot + gap / 2, acc = 0;
          var segs = opts.series.filter(function (s) { return s.values[i] > 0; });
          segs.forEach(function (s, k) {
            var v = s.values[i];
            var y0 = y(acc), y1 = y(acc + v);
            var h = Math.max(1, y0 - y1 - (k < segs.length - 1 ? 2 : 0)); // 2px surface gap between segments
            if (k === segs.length - 1) {
              var r = Math.min(4, bw / 2, h);
              var top = y0 - h;
              el('path', { d: 'M' + bx + ',' + y0 + 'V' + (top + r) + 'Q' + bx + ',' + top + ' ' + (bx + r) + ',' + top + 'H' + (bx + bw - r) + 'Q' + (bx + bw) + ',' + top + ' ' + (bx + bw) + ',' + (top + r) + 'V' + y0 + 'Z', fill: s.color }, svg);
            } else {
              el('rect', { x: bx, y: y0 - h, width: bw, height: h, fill: s.color }, svg);
            }
            acc += v;
          });
          var hit = el('rect', { x: m.l + i * slot, y: m.t, width: slot, height: ih, class: 'hit' }, svg);
          var on = function (ev) {
            var html = '<div class="tt-h">' + esc(opts.tipTitle(i)) + '</div>';
            opts.series.slice().reverse().forEach(function (s) { html += row(s.color, s.name, opts.fmt(s.values[i] || 0)); });
            html += row(null, 'Total', opts.fmt(totals[i]));
            showTip(html, ev.clientX, ev.clientY);
          };
          hit.addEventListener('mousemove', on);
          hit.addEventListener('touchstart', function (e) { on(e.touches[0]); }, { passive: true });
          hit.addEventListener('mouseleave', hideTip);
          if (i % every === 0) {
            var lx = el('text', { x: bx + bw / 2, y: H - 6, 'text-anchor': 'middle' }, svg);
            lx.textContent = opts.xLabel(i);
          }
        })(i);
      }
    });
  }

  /** Horizontal bar list (HTML). items: [{ label, value, display, sub, title }], opts: { color, max } */
  function hbars(container, items, opts) {
    opts = opts || {};
    if (!items.length) { container.innerHTML = '<div class="empty small">No data for this period</div>'; return; }
    var max = opts.max || Math.max.apply(null, items.map(function (i) { return i.value; }).concat([1]));
    container.innerHTML = '<div class="hbars">' + items.map(function (it, idx) {
      var pct = max > 0 ? Math.max(0.5, (it.value / max) * 100) : 0;
      return '<div class="hbar" data-i="' + idx + '"><div class="l" title="' + esc(it.label) + '">' + esc(it.label) + '</div>' +
        '<div class="track"><i style="width:' + pct.toFixed(2) + '%;background:' + (it.color || opts.color || 'var(--s1)') + '"></i></div>' +
        '<div class="v"><b>' + esc(it.display) + '</b>' + (it.sub ? ' <span class="faint">' + esc(it.sub) + '</span>' : '') + '</div></div>';
    }).join('') + '</div>';
    if (opts.tip) {
      container.querySelectorAll('.hbar').forEach(function (n) {
        var it = items[+n.getAttribute('data-i')];
        n.addEventListener('mousemove', function (ev) { showTip(opts.tip(it), ev.clientX, ev.clientY); });
        n.addEventListener('mouseleave', hideTip);
      });
    }
  }

  /** Part-to-whole bar + legend table. items: [{ label, value, color, display }] */
  function share(container, items, opts) {
    opts = opts || {};
    var total = items.reduce(function (a, i) { return a + i.value; }, 0);
    if (!total) { container.innerHTML = '<div class="empty small">No data for this period</div>'; return; }
    var parts = items.filter(function (i) { return i.value > 0; });
    container.innerHTML = '<div class="share" role="img" aria-label="' + esc(opts.aria || 'Share') + '">' + parts.map(function (i, k) {
      return '<i data-k="' + k + '" style="flex:' + i.value + ' 1 0;background:' + i.color + '"></i>';
    }).join('') + '</div><div class="share-legend">' + parts.map(function (i) {
      return '<div class="row"><i style="background:' + i.color + '"></i><span>' + esc(i.label) + '</span><span class="v">' + esc(i.display) + '</span><span class="p">' + ((i.value / total) * 100).toFixed(1) + '%</span></div>';
    }).join('') + '</div>';
    container.querySelectorAll('.share i').forEach(function (n) {
      var it = parts[+n.getAttribute('data-k')];
      n.addEventListener('mousemove', function (ev) { showTip('<div class="tt-h">' + esc(it.label) + '</div>' + row(it.color, it.display, ((it.value / total) * 100).toFixed(1) + '%'), ev.clientX, ev.clientY); });
      n.addEventListener('mouseleave', hideTip);
    });
  }

  /** 7x24 heatmap with a sequential one-hue ramp. matrix[day][hour] = value. */
  function heatmap(container, matrix, opts) {
    var max = 0;
    matrix.forEach(function (r) { r.forEach(function (v) { if (v > max) max = v; }); });
    var steps = ['var(--q0)', 'var(--q1)', 'var(--q2)', 'var(--q3)', 'var(--q4)', 'var(--q5)'];
    var step = function (v) { return v <= 0 || !max ? steps[0] : steps[Math.min(5, 1 + Math.floor((v / max) * 4.999))]; };
    var html = '<div class="heatmap" role="img" aria-label="' + esc(opts.aria || 'Heatmap') + '"><span></span>';
    for (var h = 0; h < 24; h++) html += '<span class="cl">' + (h % 3 === 0 ? esc(opts.hourLabel(h)) : '') + '</span>';
    opts.order.forEach(function (d) {
      html += '<span class="rl">' + esc(opts.dayLabel(d)) + '</span>';
      for (var h2 = 0; h2 < 24; h2++) html += '<span class="cell" data-d="' + d + '" data-h="' + h2 + '" style="background:' + step(matrix[d][h2]) + '"></span>';
    });
    html += '</div><div class="heat-scale"><span>Less</span>' + steps.map(function (s) { return '<i style="background:' + s + '"></i>'; }).join('') + '<span>More</span></div>';
    container.innerHTML = html;
    container.querySelectorAll('.cell').forEach(function (c) {
      c.addEventListener('mousemove', function (ev) { showTip(opts.tip(+c.getAttribute('data-d'), +c.getAttribute('data-h')), ev.clientX, ev.clientY); });
      c.addEventListener('mouseleave', hideTip);
    });
  }

  global.MSCharts = { line: line, bars: bars, stacked: stacked, hbars: hbars, share: share, heatmap: heatmap, showTip: showTip, hideTip: hideTip, esc: esc, row: row };
})(window);
