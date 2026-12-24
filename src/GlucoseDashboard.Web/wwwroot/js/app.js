const $ = (id) => document.getElementById(id);
const cssVar = (name) => getComputedStyle(document.documentElement).getPropertyValue(name).trim();

const LOW = 70, HIGH = 180, VERY_LOW = 54, VERY_HIGH = 250;

const state = {
  full: null,
  from: null,
  to: null,
  eventType: '',
  heatMetric: 'mean_mgdl',
  data: {},
  charts: {},
};

const toMs = (s) => new Date(s.replace(' ', 'T')).getTime();
const fmtDate = (s) => new Date(s.length === 10 ? s + 'T00:00:00' : s.replace(' ', 'T'))
  .toLocaleDateString(undefined, { month: 'short', day: 'numeric', year: 'numeric' });
const fmtDateTime = (s) => new Date(s.replace(' ', 'T'))
  .toLocaleString(undefined, { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' });
const fmtTime = (ms) => new Date(ms).toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' });
const hourLabel = (h) => (h === 0 ? '12am' : h === 12 ? '12pm' : h < 12 ? `${h}am` : `${h - 12}pm`);
const num = (v, d = 0) => (v === null || v === undefined ? '—' : Number(v).toFixed(d));
const signed = (v) => {
  if (v === null || v === undefined) return '—';
  const r = Math.round(v);
  return r > 0 ? `+${r}` : r < 0 ? `−${Math.abs(r)}` : '0';
};
const minutesBetween = (a, b) => Math.round((toMs(b) - toMs(a)) / 60000);
const durationText = (min) => (min >= 60 ? `${Math.floor(min / 60)} h${min % 60 ? ` ${min % 60} min` : ''}` : `${min} min`);
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const addDays = (iso, n) => {
  const d = new Date(iso + 'T00:00:00');
  d.setDate(d.getDate() + n);
  return d.toISOString().slice(0, 10);
};

function rangeColor(bucket) {
  return cssVar({ very_low: '--very-low', low: '--low', in_range: '--in-range', high: '--high', very_high: '--very-high' }[bucket]);
}

async function api(path) {
  const sep = path.includes('?') ? '&' : '?';
  const res = await fetch(`/api/${path}${sep}from=${state.from}&to=${state.to}`);
  if (!res.ok) {
    const problem = await res.json().catch(() => ({}));
    throw new Error(problem.detail || problem.title || res.statusText);
  }
  return res.json();
}

function showError(err) {
  const box = $('error');
  box.hidden = false;
  box.textContent = `Couldn't load data: ${err.message}`;
}

async function init() {
  try {
    const res = await fetch('/api/range');
    if (!res.ok) {
      const p = await res.json().catch(() => ({}));
      throw new Error(p.detail || res.statusText);
    }
    state.full = await res.json();
    state.from = state.full.from;
    state.to = state.full.to;

    for (const id of ['from', 'to']) {
      $(id).min = state.full.from;
      $(id).max = state.full.to;
    }
    syncInputs();
    wireControls();
    await load();
  } catch (err) {
    showError(err);
    $('subtitle').textContent = 'No data loaded';
  }
}

function syncInputs() {
  $('from').value = state.from;
  $('to').value = state.to;
}

function wireControls() {
  $('presets').addEventListener('click', (e) => {
    const btn = e.target.closest('button');
    if (!btn) return;
    document.querySelectorAll('#presets button').forEach((b) => b.classList.toggle('active', b === btn));
    const days = btn.dataset.days;
    state.to = state.full.to;
    state.from = days === 'all' ? state.full.from : maxDate(state.full.from, addDays(state.full.to, -(Number(days) - 1)));
    syncInputs();
    load();
  });

  for (const id of ['from', 'to']) {
    $(id).addEventListener('change', () => {
      if (!$('from').value || !$('to').value) return;
      state.from = $('from').value;
      state.to = $('to').value;
      document.querySelectorAll('#presets button').forEach((b) => b.classList.remove('active'));
      load();
    });
  }

  for (const id of ['showMeals', 'showExercise', 'showEvents']) $(id).addEventListener('change', renderTrend);

  document.querySelectorAll('input[name=heatMetric]').forEach((r) =>
    r.addEventListener('change', () => { state.heatMetric = r.value; renderHeatmap(); }));

  document.querySelectorAll('input[name=eventType]').forEach((r) =>
    r.addEventListener('change', () => { state.eventType = r.value; renderEvents(); }));

  window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', renderAll);
}

const maxDate = (a, b) => (a > b ? a : b);

async function load() {
  try {
    $('error').hidden = true;
    const [summary, readings, activities, events, hourly, blocks, heatmap, daily, meals, exercise, insights] =
      await Promise.all([
        api('summary'), api('readings'), api('activities'), api('events'), api('hourly'),
        api('time-blocks'), api('heatmap'), api('daily'), api('meals'), api('exercise'), api('insights'),
      ]);
    state.data = { summary, readings, activities, events, hourly, blocks, heatmap, daily, meals, exercise, insights };
    renderAll();
  } catch (err) {
    showError(err);
  }
}

function renderAll() {
  if (!state.data.summary) return;
  Chart.defaults.font.family = 'system-ui, -apple-system, "Segoe UI", sans-serif';
  Chart.defaults.color = cssVar('--text-2');
  Chart.defaults.borderColor = cssVar('--grid');
  Chart.defaults.animation = false;

  renderSummary();
  renderTimeInRange();
  renderTrend();
  renderInsights();
  renderAgp();
  renderBlocks();
  renderHeatmap();
  renderDaily();
  renderMeals();
  renderExercise();
  renderEvents();
  renderMealLog();
}

function renderSummary() {
  const s = state.data.summary;
  $('subtitle').textContent =
    `${fmtDate(s.from)} – ${fmtDate(s.to)} · ${s.readingCount.toLocaleString()} readings over ${s.daysCovered} days`;

  const badge = (ok, good, bad) => `<span class="badge ${ok ? 'good' : 'bad'}">${ok ? good : bad}</span>`;
  const tiles = [
    { label: 'Average glucose', value: num(s.meanMgdl), unit: 'mg/dL', note: `SD ${num(s.sdMgdl)} mg/dL` },
    { label: 'GMI (estimated A1C)', value: num(s.gmiPct, 1), unit: '%', note: 'from average glucose' },
    { label: 'Time in range', value: num(s.timeInRange.inRange, 1), unit: '%', note: badge(s.timeInRange.inRange >= 70, 'Meets ≥70% goal', 'Below 70% goal') },
    { label: 'Glucose variability (CV)', value: num(s.cvPct, 1), unit: '%', note: badge(s.cvPct <= 36, 'Stable (≤36%)', 'Unstable (>36%)') },
    { label: 'High events', value: s.highEvents, unit: '', note: '>180 for 15+ min' },
    { label: 'Low events', value: s.lowEvents, unit: '', note: '<70 for 15+ min' },
    { label: 'Readings', value: s.readingCount.toLocaleString(), unit: '', note: `sensor active ${num(s.sensorActivePct, 1)}%` },
  ];
  $('kpis').innerHTML = tiles.map((t) => `
    <div class="kpi">
      <div class="label">${t.label}</div>
      <div class="value">${t.value}${t.unit ? `<small>${t.unit}</small>` : ''}</div>
      <div class="note">${t.note}</div>
    </div>`).join('');
}

function renderTimeInRange() {
  const t = state.data.summary.timeInRange;
  const parts = [
    { key: 'very_low', label: 'Very low <54', v: t.veryLow },
    { key: 'low', label: 'Low 54–69', v: t.low },
    { key: 'in_range', label: 'In range 70–180', v: t.inRange },
    { key: 'high', label: 'High 181–250', v: t.high },
    { key: 'very_high', label: 'Very high >250', v: t.veryHigh },
  ];
  $('tirBar').innerHTML = parts.filter((p) => p.v > 0)
    .map((p) => `<div style="flex:${p.v};background:${rangeColor(p.key)}" title="${p.label}: ${p.v}%"></div>`).join('');
  $('tirLegend').innerHTML = parts
    .map((p) => `<li><span class="swatch" style="background:${rangeColor(p.key)}"></span>${p.label} <b>${num(p.v, 1)}%</b></li>`).join('');
  $('tirBar').setAttribute('aria-label', parts.map((p) => `${p.label}: ${p.v}%`).join(', '));
}

const targetBand = {
  id: 'targetBand',
  beforeDatasetsDraw(chart, _args, opts) {
    const { ctx, chartArea: a, scales: { y } } = chart;
    if (!y) return;
    const top = y.getPixelForValue(HIGH), bottom = y.getPixelForValue(LOW);
    ctx.save();
    ctx.fillStyle = opts.color;
    ctx.fillRect(a.left, top, a.right - a.left, bottom - top);
    ctx.strokeStyle = opts.lineColor;
    ctx.setLineDash([4, 4]);
    ctx.lineWidth = 1;
    for (const yy of [top, bottom]) {
      ctx.beginPath(); ctx.moveTo(a.left, yy); ctx.lineTo(a.right, yy); ctx.stroke();
    }
    ctx.restore();
  },
};

const eventShading = {
  id: 'eventShading',
  beforeDatasetsDraw(chart, _args, opts) {
    if (!opts.events?.length) return;
    const { ctx, chartArea: a, scales: { x } } = chart;
    ctx.save();
    for (const e of opts.events) {
      const x0 = Math.max(a.left, x.getPixelForValue(toMs(e.start_time)));
      const x1 = Math.min(a.right, x.getPixelForValue(toMs(e.end_time) + 5 * 60000));
      if (x1 <= a.left || x0 >= a.right) continue;
      ctx.fillStyle = e.event_type === 'high' ? opts.highColor : opts.lowColor;
      ctx.fillRect(x0, a.top, Math.max(1, x1 - x0), a.bottom - a.top);
    }
    ctx.restore();
  },
};

function withAlpha(hex, alpha) {
  const n = parseInt(hex.replace('#', ''), 16);
  return `rgba(${(n >> 16) & 255}, ${(n >> 8) & 255}, ${n & 255}, ${alpha})`;
}

function renderTrend() {
  const { readings, activities, events } = state.data;
  if (!readings) return;

  const points = [];
  let prev = null;
  for (const [t, v] of readings) {
    const x = toMs(t);
    if (prev !== null && x - prev > 15 * 60000) points.push({ x: prev + 60000, y: null });
    points.push({ x, y: v });
    prev = x;
  }

  const meals = $('showMeals').checked ? activities.filter((a) => a.event_type === 'meal' && a.glucose_at_event !== null) : [];
  const workouts = $('showExercise').checked ? activities.filter((a) => a.event_type === 'exercise' && a.glucose_at_event !== null) : [];
  const shaded = $('showEvents').checked ? events : [];

  const line = cssVar('--line'), lineHigh = cssVar('--line-high'), lineLow = cssVar('--line-low');
  const mealColor = cssVar('--meal'), exColor = cssVar('--exercise');
  const surface = cssVar('--surface');

  $('trendLegend').innerHTML = `
    <li><span class="swatch line" style="background:${line}"></span>Glucose</li>
    <li><span class="swatch line" style="background:${lineHigh}"></span>Above 180</li>
    <li><span class="swatch line" style="background:${lineLow}"></span>Below 70</li>
    <li><span class="swatch band" style="background:${withAlpha(cssVar('--in-range'), 0.18)}"></span>Target 70–180</li>
    <li><span class="swatch tri" style="border-bottom-color:${mealColor}"></span>Meal</li>
    <li><span class="swatch diamond" style="background:${exColor}"></span>Exercise</li>`;

  const mealsData = meals.map((a) => ({ x: toMs(a.event_time), y: a.glucose_at_event, a }));
  const exData = workouts.map((a) => ({ x: toMs(a.event_time), y: a.glucose_at_event, a }));

  const config = {
    type: 'line',
    data: {
      datasets: [
        {
          label: 'Glucose',
          data: points,
          parsing: false,
          normalized: true,
          spanGaps: false,
          borderWidth: 2,
          pointRadius: 0,
          pointHoverRadius: 4,
          borderColor: line,
          segment: {
            borderColor: (ctx) => {
              const a = ctx.p0.parsed.y, b = ctx.p1.parsed.y;
              if (a > HIGH || b > HIGH) return lineHigh;
              if (a < LOW || b < LOW) return lineLow;
              return line;
            },
          },
        },
        {
          type: 'scatter', label: 'Meal', data: mealsData, parsing: false,
          pointStyle: 'triangle', pointRadius: 7, pointHoverRadius: 9,
          backgroundColor: mealColor, borderColor: surface, borderWidth: 2,
        },
        {
          type: 'scatter', label: 'Exercise', data: exData, parsing: false,
          pointStyle: 'rectRot', pointRadius: 6, pointHoverRadius: 8,
          backgroundColor: exColor, borderColor: surface, borderWidth: 2,
        },
      ],
    },
    options: {
      responsive: true,
      maintainAspectRatio: false,
      interaction: { mode: 'nearest', axis: 'x', intersect: false },
      scales: {
        x: {
          type: 'time',
          min: toMs(state.from + ' 00:00:00'),
          max: toMs(addDays(state.to, 1) + ' 00:00:00'),
          time: { tooltipFormat: 'PPp' },
          grid: { display: false },
          border: { color: cssVar('--axis') },
        },
        y: {
          min: 40, max: 320,
          ticks: { stepSize: 40 },
          title: { display: true, text: 'mg/dL' },
          border: { display: false },
        },
      },
      plugins: {
        legend: { display: false },
        targetBand: { color: withAlpha(cssVar('--in-range'), 0.08), lineColor: withAlpha(cssVar('--in-range'), 0.6) },
        eventShading: { events: shaded, highColor: withAlpha(cssVar('--high'), 0.12), lowColor: withAlpha(cssVar('--low'), 0.14) },
        tooltip: {
          callbacks: {
            title: (items) => (items.length ? new Date(items[0].parsed.x).toLocaleString(undefined, { weekday: 'short', month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' }) : ''),
            label: (item) => {
              const raw = item.raw;
              if (item.datasetIndex === 0) return `Glucose: ${item.parsed.y} mg/dL`;
              if (item.datasetIndex === 1) return `Meal: ${raw.a.description ?? 'carbs'}${raw.a.carbs_g ? ` (${raw.a.carbs_g} g carbs)` : ''}`;
              return `Exercise: ${raw.a.description ?? raw.a.subtype ?? ''} ${raw.a.subtype ? `· ${raw.a.subtype}` : ''} · ${raw.a.duration_min ?? '?'} min`;
            },
          },
        },
      },
    },
    plugins: [targetBand, eventShading],
  };

  state.charts.trend?.destroy();
  state.charts.trend = new Chart($('trendChart'), config);
}

function renderInsights() {
  const items = state.data.insights;
  $('insights').innerHTML = items.length
    ? items.map((t) => `<li>${esc(t)}</li>`).join('')
    : '<li class="muted">Not enough data in this range.</li>';
}

function renderAgp() {
  const rows = state.data.hourly;
  const accent = cssVar('--line');
  const labels = rows.map((r) => hourLabel(r.hour_of_day));
  const series = (k) => rows.map((r) => r[k]);

  $('agpLegend').innerHTML = `
    <li><span class="swatch line" style="background:${accent}"></span>Median</li>
    <li><span class="swatch band" style="background:${withAlpha(accent, 0.35)}"></span>25–75%</li>
    <li><span class="swatch band" style="background:${withAlpha(accent, 0.14)}"></span>10–90%</li>
    <li><span class="swatch band" style="background:${withAlpha(cssVar('--in-range'), 0.18)}"></span>Target 70–180</li>`;

  const band = (label, key, fill, color) => ({
    label, data: series(key), borderWidth: 0, pointRadius: 0, fill, backgroundColor: color, tension: 0.35,
  });

  state.charts.agp?.destroy();
  state.charts.agp = new Chart($('agpChart'), {
    type: 'line',
    data: {
      labels,
      datasets: [
        band('10th', 'p10', false, 'transparent'),
        band('90th', 'p90', '-1', withAlpha(accent, 0.14)),
        band('25th', 'p25', false, 'transparent'),
        band('75th', 'p75', '-1', withAlpha(accent, 0.3)),
        { label: 'Median', data: series('p50'), borderColor: accent, borderWidth: 2, pointRadius: 0, pointHoverRadius: 4, tension: 0.35, fill: false },
      ],
    },
    options: {
      responsive: true,
      maintainAspectRatio: false,
      interaction: { mode: 'index', intersect: false },
      scales: {
        x: { grid: { display: false }, ticks: { maxRotation: 0, autoSkip: true, maxTicksLimit: 12 } },
        y: { min: 40, max: 320, ticks: { stepSize: 40 }, border: { display: false }, title: { display: true, text: 'mg/dL' } },
      },
      plugins: {
        legend: { display: false },
        targetBand: { color: withAlpha(cssVar('--in-range'), 0.08), lineColor: withAlpha(cssVar('--in-range'), 0.6) },
        tooltip: {
          itemSort: (a, b) => b.parsed.y - a.parsed.y,
          callbacks: {
            label: (i) => `${i.dataset.label}: ${Math.round(i.parsed.y)} mg/dL`,
            afterBody: (items) => {
              const r = rows[items[0].dataIndex];
              return [`${r.pct_high}% above 180 · ${r.pct_low}% below 70`, `${r.readings} readings`];
            },
          },
        },
      },
    },
    plugins: [targetBand],
  });
}

function table(el, columns, rows, emptyText = 'No data in this range.') {
  const head = `<thead><tr>${columns.map((c) => `<th class="${c.num ? 'num' : ''}">${c.label}</th>`).join('')}</tr></thead>`;
  const body = rows.length
    ? rows.map((r) => `<tr>${columns.map((c) => {
        const v = c.html ? c.html(r) : esc(c.fmt ? c.fmt(r[c.key], r) : r[c.key]);
        return `<td class="${c.num ? 'num' : ''} ${c.wrap ? 'wrap' : ''}">${v}</td>`;
      }).join('')}</tr>`).join('')
    : `<tr><td colspan="${columns.length}" class="muted">${emptyText}</td></tr>`;
  el.innerHTML = head + `<tbody>${body}</tbody>`;
}

function renderBlocks() {
  table($('blocksTable'), [
    { key: 'time_block', label: 'Time of day' },
    { key: 'mean_mgdl', label: 'Avg mg/dL', num: true, fmt: (v) => num(v) },
    { key: 'pct_in_range', label: 'In range', num: true, fmt: (v) => `${num(v, 1)}%` },
    { key: 'pct_high', label: '>180', num: true, fmt: (v) => `${num(v, 1)}%` },
    { key: 'pct_low', label: '<70', num: true, fmt: (v) => `${num(v, 1)}%` },
    { key: 'high_events', label: 'High events', num: true },
    { key: 'low_events', label: 'Low events', num: true },
  ], state.data.blocks);
}

function renderExercise() {
  const { byIntensity } = state.data.exercise;
  table($('exerciseTable'), [
    { key: 'intensity', label: 'Intensity' },
    { key: 'sessions', label: 'Sessions', num: true },
    { key: 'avgMinutes', label: 'Avg length', num: true, fmt: (v) => `${num(v)} min` },
    { key: 'avgChangeDuring', label: 'Change during', num: true, fmt: (v) => `${signed(v)} mg/dL` },
    { key: 'avgDropTo6hLow', label: 'Drop to 6 h low', num: true, fmt: (v) => `−${num(v)} mg/dL` },
    { key: 'pctFollowedByLow', label: 'Followed by low', num: true, fmt: (v) => `${num(v)}%` },
  ], byIntensity, 'No exercise logged in this range.');
}

function renderEvents() {
  const rows = state.data.events.filter((e) => !state.eventType || e.event_type === state.eventType);
  const context = (e) => {
    const parts = [];
    if (e.prior_meal_time) parts.push(`Meal ${durationText(minutesBetween(e.prior_meal_time, e.start_time))} before${e.prior_meal ? `: ${esc(e.prior_meal)}` : ''}`);
    if (e.prior_exercise_time) parts.push(`Exercise ${durationText(minutesBetween(e.prior_exercise_time, e.start_time))} before${e.prior_exercise ? `: ${esc(e.prior_exercise)}` : ''}`);
    return parts.length ? parts.join(' · ') : '<span class="muted">—</span>';
  };
  table($('eventsTable'), [
    {
      label: 'Event',
      html: (e) => {
        const isHigh = e.event_type === 'high';
        const lvl2 = e.severity === 'level_2';
        const color = isHigh ? (lvl2 ? '--very-high' : '--high') : (lvl2 ? '--very-low' : '--low');
        const name = isHigh ? (lvl2 ? 'Very high' : 'High') : (lvl2 ? 'Very low' : 'Low');
        return `<span class="tag" style="--c:${cssVar(color)}">${name}</span>`;
      },
    },
    { key: 'start_time', label: 'Started', fmt: (v) => fmtDateTime(v) },
    { key: 'duration_min', label: 'Lasted', num: true, fmt: (v) => durationText(v) },
    { key: 'extreme_mgdl', label: 'Peak / nadir', num: true, fmt: (v) => `${v} mg/dL` },
    { label: 'What came before', html: context, wrap: true },
  ], rows, 'No events in this range.');
}

function renderMealLog() {
  table($('mealsTable'), [
    { key: 'event_time', label: 'When', fmt: (v) => fmtDateTime(v) },
    { key: 'meal_slot', label: 'Meal', fmt: (v) => v.charAt(0).toUpperCase() + v.slice(1) },
    { key: 'description', label: 'Food', fmt: (v) => v ?? '—', wrap: true },
    { key: 'carbs_g', label: 'Carbs', num: true, fmt: (v) => (v === null ? '—' : `${num(v)} g`) },
    { key: 'baseline_mgdl', label: 'Before', num: true },
    { key: 'peak_mgdl', label: 'Peak', num: true },
    { key: 'rise_mgdl', label: 'Rise', num: true, fmt: (v) => signed(v) },
    { key: 'minutes_to_peak', label: 'Time to peak', num: true, fmt: (v) => `${v} min` },
    { key: 'at_2h_mgdl', label: 'At 2 h', num: true, fmt: (v) => v ?? '—' },
    {
      label: 'Went high',
      html: (r) => (r.went_high ? `<span class="tag" style="--c:${cssVar('--high')}">Yes</span>` : '<span class="muted">No</span>'),
    },
  ], state.data.meals.meals, 'No meals logged in this range.');
}

const DAYS = [[1, 'Mon'], [2, 'Tue'], [3, 'Wed'], [4, 'Thu'], [5, 'Fri'], [6, 'Sat'], [0, 'Sun']];
const RAMPS = {
  mean_mgdl: ['#cce3fd', '#9dc8f7', '#6aabf1', '#338ced', '#2370cd', '#1757ac', '#0e3d7e'],
  pct_high: ['#fdf0d0', '#fbdc96', '#fbc54f', '#f2a600', '#d28e05', '#a86f04', '#7a5003'],
  pct_low: ['#fde2e2', '#f9b9b9', '#f28b8b', '#ec4647', '#cf2f30', '#a32526', '#761a1b'],
};

function rampColor(ramp, t) {
  const i = Math.min(ramp.length - 1, Math.max(0, Math.round(t * (ramp.length - 1))));
  return ramp[i];
}

function renderHeatmap() {
  const rows = state.data.heatmap;
  const metric = state.heatMetric;
  const ramp = RAMPS[metric];
  const lookup = new Map(rows.map((r) => [`${r.day_of_week}-${r.hour_of_day}`, r]));
  const values = rows.map((r) => r[metric]);
  const lo = metric === 'mean_mgdl' ? Math.min(...values) : 0;
  const hi = Math.max(...values, metric === 'mean_mgdl' ? lo + 1 : 1);
  const unit = metric === 'mean_mgdl' ? ' mg/dL' : '%';

  let html = '<div></div>' + Array.from({ length: 24 }, (_, h) => `<div class="hl">${h % 3 === 0 ? hourLabel(h) : ''}</div>`).join('');
  for (const [d, name] of DAYS) {
    html += `<div class="rl">${name}</div>`;
    for (let h = 0; h < 24; h++) {
      const r = lookup.get(`${d}-${h}`);
      const bg = r ? rampColor(ramp, (r[metric] - lo) / (hi - lo)) : cssVar('--grid');
      html += `<div class="cell" style="background:${bg}" data-k="${d}-${h}" data-day="${name}" data-hour="${h}"></div>`;
    }
  }
  const el = $('heatmap');
  el.innerHTML = html;
  el.setAttribute('aria-label', `Heatmap of ${metric} by weekday and hour`);

  $('heatScale').innerHTML =
    `<span>${num(lo)}${unit}</span><span class="ramp" style="background:linear-gradient(90deg, ${ramp.join(',')})"></span><span>${num(hi)}${unit}</span>`;

  const tip = $('heatTip');
  el.onmousemove = (e) => {
    const cell = e.target.closest('.cell');
    if (!cell) { tip.hidden = true; return; }
    const r = lookup.get(cell.dataset.k);
    tip.innerHTML = r
      ? `<div>${cell.dataset.day} ${hourLabel(+cell.dataset.hour)}–${hourLabel((+cell.dataset.hour + 1) % 24)}</div>
         <div>Average <b>${num(r.mean_mgdl)} mg/dL</b></div>
         <div>Above 180 <b>${num(r.pct_high, 1)}%</b> · below 70 <b>${num(r.pct_low, 1)}%</b></div>
         <div class="muted">${r.readings} readings</div>`
      : 'No readings';
    tip.hidden = false;
    const x = Math.min(e.clientX + 14, window.innerWidth - tip.offsetWidth - 8);
    tip.style.left = `${x}px`;
    tip.style.top = `${e.clientY + 14}px`;
  };
  el.onmouseleave = () => { tip.hidden = true; };
}

function renderDaily() {
  const rows = state.data.daily;
  const buckets = [
    ['pct_very_low', 'Very low <54', 'very_low'],
    ['pct_low', 'Low 54–69', 'low'],
    ['pct_in_range', 'In range', 'in_range'],
    ['pct_high', 'High 181–250', 'high'],
    ['pct_very_high', 'Very high >250', 'very_high'],
  ];
  $('dailyLegend').innerHTML = buckets
    .map(([, label, key]) => `<li><span class="swatch" style="background:${rangeColor(key)}"></span>${label}</li>`).join('');

  state.charts.daily?.destroy();
  state.charts.daily = new Chart($('dailyChart'), {
    type: 'bar',
    data: {
      labels: rows.map((r) => new Date(r.reading_date + 'T00:00:00').toLocaleDateString(undefined, { month: 'short', day: 'numeric' })),
      datasets: buckets.map(([k, label, key]) => ({
        label,
        data: rows.map((r) => r[k]),
        backgroundColor: rangeColor(key),
        borderColor: cssVar('--surface'),
        borderWidth: { top: 1, bottom: 1 },
        borderSkipped: false,
        barPercentage: 0.92,
        categoryPercentage: 0.92,
      })),
    },
    options: {
      responsive: true,
      maintainAspectRatio: false,
      interaction: { mode: 'index', intersect: false },
      scales: {
        x: { stacked: true, grid: { display: false }, ticks: { maxRotation: 0, autoSkip: true, maxTicksLimit: 14 } },
        y: { stacked: true, min: 0, max: 100, ticks: { callback: (v) => `${v}%` }, border: { display: false } },
      },
      plugins: {
        legend: { display: false },
        tooltip: {
          itemSort: (a, b) => b.datasetIndex - a.datasetIndex,
          callbacks: {
            label: (i) => `${i.dataset.label}: ${num(i.parsed.y, 1)}%`,
            afterBody: (items) => `Average ${num(rows[items[0].dataIndex].mean_mgdl)} mg/dL`,
          },
        },
      },
    },
  });
}

const barValueLabels = {
  id: 'barValueLabels',
  afterDatasetsDraw(chart, _args, opts) {
    const { ctx } = chart;
    ctx.save();
    ctx.fillStyle = opts.color;
    ctx.font = '600 12px system-ui, -apple-system, "Segoe UI", sans-serif';
    ctx.textBaseline = 'middle';
    chart.getDatasetMeta(0).data.forEach((bar, i) => {
      const v = chart.data.datasets[0].data[i];
      if (v !== null) ctx.fillText(`+${Math.round(v)} mg/dL`, bar.x + 6, bar.y);
    });
    ctx.restore();
  },
};

function renderMeals() {
  const { bySlot, biggestSpikes, exerciseAfterMeal } = state.data.meals;
  const cap = (s) => s.charAt(0).toUpperCase() + s.slice(1);

  state.charts.meal?.destroy();
  state.charts.meal = new Chart($('mealChart'), {
    type: 'bar',
    data: {
      labels: bySlot.map((s) => cap(s.slot)),
      datasets: [{
        label: 'Average rise',
        data: bySlot.map((s) => s.avgRise),
        backgroundColor: cssVar('--meal'),
        borderRadius: { topRight: 4, bottomRight: 4 },
        borderSkipped: 'start',
        barThickness: 22,
      }],
    },
    options: {
      indexAxis: 'y',
      responsive: true,
      maintainAspectRatio: false,
      layout: { padding: { right: 80 } },
      scales: {
        x: { beginAtZero: true, title: { display: true, text: 'mg/dL rise' }, border: { display: false } },
        y: { grid: { display: false } },
      },
      plugins: {
        legend: { display: false },
        barValueLabels: { color: cssVar('--text') },
        tooltip: {
          callbacks: {
            label: (i) => {
              const s = bySlot[i.dataIndex];
              return [
                `Average rise: +${num(s.avgRise)} mg/dL`,
                `Average peak: ${num(s.avgPeak)} mg/dL after ~${num(s.avgMinutesToPeak)} min`,
                `Average carbs: ${num(s.avgCarbs)} g · ${s.meals} meals`,
                `${num(s.pctWentHigh)}% went above 180`,
              ];
            },
          },
        },
      },
    },
    plugins: [barValueLabels],
  });

  const w = exerciseAfterMeal.withExercise, wo = exerciseAfterMeal.withoutExercise;
  $('walkStat').innerHTML = w.meals > 0 && wo.meals > 0
    ? `Meals followed by exercise within 90 min rose <b>${signed(w.avgRise)} mg/dL</b> on average (${w.meals} meals) vs <b>${signed(wo.avgRise)} mg/dL</b> without (${wo.meals} meals).`
    : '';

  table($('foodTable'), [
    { key: 'food', label: 'Food', wrap: true },
    { key: 'times', label: 'Times', num: true },
    { key: 'avgCarbs', label: 'Avg carbs', num: true, fmt: (v) => (v === null ? '—' : `${num(v)} g`) },
    { key: 'avgRise', label: 'Avg rise', num: true, fmt: (v) => signed(v) },
    { key: 'avgPeak', label: 'Avg peak', num: true, fmt: (v) => num(v) },
  ], biggestSpikes.slice(0, 10), 'Log meal descriptions to see per-food results.');
}

init();
