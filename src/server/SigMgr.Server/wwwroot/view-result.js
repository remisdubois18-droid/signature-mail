import { state, h, api, issuesList, previewFrame, isoToday, frDate, contextLink, routeHref, pageHeader } from './core.js';
import { dayText } from './ui-affectations-text.js';

// ---------- vue : qui reçoit quoi ----------
// Adresse : #/result[/rule:<id> | /template:<id> | /template:none][?date=aaaa-mm-jj&q=…&template=…&rule=…]
// Les filtres choisis sont recopiés dans l'adresse : un « Retour » depuis une fiche ou une affectation les retrouve.
// Écran simple : une recherche et un bouton « Filtres » (panneau : signature, affectation, date) ; les filtres actifs
// restent visibles sous forme de puces. Tableau Personne / Signature (l'affectation en petit sous la signature ; le
// verrouillage dans « Pourquoi cette signature ? » et dans l'export). Liste affichée par paquets (annuaire volumineux).

const STEP = 200;
// Retenus pendant la session : l'écran se redessine quand la date change (panneau ouvert) ou d'une personne à l'autre.
let filtersOpen = false;
let whyOpen = false;

export async function renderResult(main, arg, params) {
  const p = params || new URLSearchParams();
  const filters = { q: p.get('q') || '', template: p.get('template') || '', rule: p.get('rule') || '' };
  if (arg && arg.startsWith('rule:')) { filters.rule = arg.slice(5); filters.template = filters.template || ''; }
  if (arg && arg.startsWith('template:')) { filters.template = arg.slice(9); }
  // La date vient de l'adresse (aujourd'hui sinon) : un lien partagé ou un « Retour » montre la même chose.
  const requestedDate = p.get('date');
  const day = requestedDate && /^\d{4}-\d{2}-\d{2}$/.test(requestedDate) ? requestedDate : isoToday();
  const isToday = day === isoToday();
  state.previewDate = isToday ? '' : day;
  const dateQuery = '&date=' + day;
  const res = await api('GET', '/api/assignments?' + dateQuery.slice(1));
  const head = pageHeader({
    title: 'Qui reçoit quoi',
    description: 'La signature de chaque adresse, avant publication.',
    help: [
      'Résultat des affectations enregistrées, adresse par adresse. Rien n\'est envoyé aux postes tant que vous n\'avez pas publié.',
      'Cliquez sur une personne pour voir sa signature et pourquoi elle la reçoit. « Filtres » : par signature, par affectation, ou à une autre date (pour voir une campagne programmée).',
      'L\'export (fichier lisible par Excel) reprend la recherche et les filtres en cours, avec l\'affectation et le verrouillage de chaque adresse.',
    ],
  });
  if (!res.data || !res.data.ok) {
    main.replaceChildren(head, h('div', { class: 'card stack' }, h('h2', { text: 'Corrections nécessaires avant publication' }), issuesList(res.data && res.data.issues)));
    return;
  }

  const rows = res.data.rows;
  const changes = res.data.scheduledChanges || [];
  const tbody = h('tbody');
  const count = h('span', { class: 'muted small-text', id: 'result-count', 'aria-live': 'polite' });
  const moreButton = h('button', { type: 'button', class: 'small', id: 'result-more', hidden: true });
  const detail = h('div', { class: 'card stack', id: 'result-detail' }, h('p', { class: 'muted', text: 'Cliquez sur une personne pour voir sa signature et pourquoi elle la reçoit.' }));
  let shown = STEP;

  // ---------- date ----------
  const goDate = (value) => { state.previewDate = value; location.hash = routeHref('result', null, { ...currentParams(), date: value === isoToday() ? '' : value }); };
  const dateInput = h('input', { type: 'date', id: 'result-date', value: day });
  dateInput.addEventListener('change', () => goDate(dateInput.value || isoToday()));

  // ---------- filtres ----------
  const search = h('input', { type: 'search', id: 'result-search', placeholder: 'Rechercher un nom ou une adresse…', value: filters.q, 'aria-label': 'Rechercher une personne ou une adresse' });
  const templateOptions = new Map();
  const ruleOptions = new Map();
  let hasNone = false;
  for (const row of rows) {
    if (row.action === 'NoSignature') hasNone = true; else templateOptions.set(row.templateId, row.templateName || row.templateId);
    ruleOptions.set(row.ruleId, row.ruleName);
  }
  const byLabel = (a, b) => String(a[1]).localeCompare(String(b[1]), 'fr');
  const templateSelect = h('select', { id: 'result-template' },
    h('option', { value: '', text: 'Toutes les signatures' }),
    [...templateOptions].sort(byLabel).map(([id, name]) => h('option', { value: id, text: name })),
    hasNone ? h('option', { value: 'none', text: 'Aucune signature' }) : null);
  const ruleSelect = h('select', { id: 'result-rule' },
    h('option', { value: '', text: 'Toutes les affectations' }),
    [...ruleOptions].sort(byLabel).map(([id, name]) => h('option', { value: id, text: name })));
  templateSelect.value = templateOptions.has(filters.template) || filters.template === 'none' ? filters.template : '';
  ruleSelect.value = ruleOptions.has(filters.rule) ? filters.rule : '';
  const exportLink = h('a', { class: 'button-link', id: 'result-export', text: 'Exporter (Excel)' });
  const clearAll = () => {
    search.value = ''; templateSelect.value = ''; ruleSelect.value = ''; shown = STEP;
    if (!isToday) { goDate(isoToday()); return; }
    apply();
  };
  const reset = h('button', { type: 'button', class: 'link-button', id: 'result-reset', text: 'Effacer les filtres', onclick: clearAll });

  const panel = h('div', { class: 'result-filter-panel', id: 'result-filters', hidden: !filtersOpen },
    h('div', { class: 'field' }, h('label', { for: 'result-template', text: 'Signature' }), templateSelect),
    h('div', { class: 'field' }, h('label', { for: 'result-rule', text: 'Affectation' }), ruleSelect),
    h('div', { class: 'field result-date-field' }, h('label', { for: 'result-date', text: 'À la date du' }),
      h('div', { class: 'row' }, dateInput, isToday ? null : h('button', { type: 'button', class: 'small', text: 'Aujourd\'hui', onclick: () => goDate(isoToday()) }))));
  const toggle = h('button', { type: 'button', id: 'result-filters-toggle', class: 'result-filters-toggle', 'aria-expanded': String(filtersOpen), 'aria-controls': 'result-filters' });
  const showPanel = (open) => {
    filtersOpen = open;
    panel.hidden = !open;
    toggle.setAttribute('aria-expanded', String(open));
  };
  toggle.addEventListener('click', () => { showPanel(panel.hidden); if (filtersOpen) templateSelect.focus(); });
  // Échap dans le panneau : le referme et revient au bouton « Filtres ».
  panel.addEventListener('keydown', (e) => { if (e.key === 'Escape') { e.preventDefault(); showPanel(false); toggle.focus(); } });
  // Filtres actifs : une puce par filtre, retirable (la date n'apparaît que si ce n'est pas aujourd'hui).
  const active = h('div', { class: 'result-active', id: 'result-active' });
  const chip = (label, value, onRemove) => h('span', { class: 'filter-chip' },
    h('span', {}, label + ' : ', h('strong', { text: value })),
    h('button', { type: 'button', class: 'chip-remove', 'aria-label': 'Retirer le filtre ' + label.toLowerCase() + ' « ' + value + ' »', text: '✕', onclick: onRemove }));

  function drawActive() {
    const chips = [];
    if (filters.template) chips.push(chip('Signature', filters.template === 'none' ? 'Aucune signature' : templateOptions.get(filters.template) || filters.template, () => { templateSelect.value = ''; shown = STEP; apply(); toggle.focus(); }));
    if (filters.rule) chips.push(chip('Affectation', ruleOptions.get(filters.rule) || filters.rule, () => { ruleSelect.value = ''; shown = STEP; apply(); toggle.focus(); }));
    if (!isToday) chips.push(chip('Date', dayText(day, true), () => goDate(isoToday())));
    toggle.replaceChildren(h('span', { text: 'Filtres' }), ...(chips.length ? [h('span', { class: 'filter-count', text: String(chips.length) })] : []));
    toggle.setAttribute('aria-label', chips.length ? 'Filtres (' + chips.length + (chips.length > 1 ? ' actifs)' : ' actif)') : 'Filtres');
    const any = chips.length || filters.q.trim();
    active.replaceChildren(...chips, any ? reset : '');
    active.hidden = !any;
  }

  function currentParams() {
    return { q: filters.q.trim(), template: filters.template, rule: filters.rule, date: isToday ? '' : day };
  }

  const matches = (row) => {
    const q = filters.q.trim().toLocaleLowerCase('fr');
    if (q && !String(row.displayName).toLocaleLowerCase('fr').includes(q) && !String(row.address).toLowerCase().includes(q)) return false;
    if (filters.template === 'none' && row.action !== 'NoSignature') return false;
    if (filters.template && filters.template !== 'none' && row.templateId !== filters.template) return false;
    if (filters.rule && row.ruleId !== filters.rule) return false;
    return true;
  };

  // ---------- lignes : Personne / Signature (l'affectation qui décide en petit) ----------
  let selectedAddress = null;
  function rowElement(row) {
    const person = row.personId ? contextLink({ href: '#/directory?personne=' + encodeURIComponent(row.personId), text: row.displayName, className: 'result-person', attrs: { title: 'Ouvrir la fiche de ' + row.displayName } }) : h('strong', { text: row.displayName });
    const signature = row.action === 'NoSignature'
      ? h('span', { class: 'pill none', text: 'Aucune signature' })
      : contextLink({ href: '#/templates/' + encodeURIComponent(row.templateId), text: row.templateName || row.templateId, className: 'result-signature', attrs: { title: 'Ouvrir le modèle' } });
    const via = h('div', { class: 'muted small-text result-via' }, 'par ',
      contextLink({ href: '#/rules?regle=' + encodeURIComponent(row.ruleId), text: '« ' + row.ruleName + ' »', className: 'result-rule', attrs: { title: 'Ouvrir l\'affectation « ' + row.ruleName + ' »' } }),
      row.action !== 'NoSignature' && row.lock !== 'Enforced' ? ' · modifiable par la personne' : null);
    const tr = h('tr', { class: 'selectable' + (row.address === selectedAddress ? ' selected' : ''), tabindex: '0', 'data-address': row.address, 'aria-label': row.displayName + ', ' + row.address + ' : voir sa signature' },
      h('td', {}, person, h('div', { class: 'muted small-text', text: row.address })),
      h('td', {}, signature, via));
    tr.addEventListener('click', (e) => { if (!e.target.closest('a')) select(row, tr); });
    tr.addEventListener('keydown', (e) => { if ((e.key === 'Enter' || e.key === ' ') && e.target === tr) { e.preventDefault(); select(row, tr); } });
    return tr;
  }

  function apply() {
    filters.q = search.value;
    filters.template = templateSelect.value;
    filters.rule = ruleSelect.value;
    const visible = rows.filter(matches);
    tbody.replaceChildren(...visible.slice(0, shown).map(rowElement));
    moreButton.hidden = visible.length <= shown;
    moreButton.textContent = 'Afficher ' + Math.min(STEP, visible.length - shown) + ' de plus (' + visible.length + ' au total)';
    count.textContent = visible.length === rows.length ? rows.length + ' adresse(s)' : visible.length + ' adresse(s) sur ' + rows.length;
    const query = new URLSearchParams({ date: day });
    if (filters.q.trim()) query.set('q', filters.q.trim());
    if (filters.template) query.set('template', filters.template);
    if (filters.rule) query.set('rule', filters.rule);
    exportLink.href = '/api/assignments/export?' + query.toString();
    exportLink.setAttribute('download', 'qui-recoit-quoi-' + day + '.csv');
    exportLink.title = 'Télécharger ces ' + visible.length + ' adresse(s), avec l\'affectation et le verrouillage';
    empty.hidden = visible.length > 0;
    drawActive();
    // Filtres dans l'adresse (sans recharger l'écran) : le « Retour » d'une fiche ou d'une affectation les retrouve.
    const target = routeHref('result', null, currentParams());
    if (location.hash !== target) history.replaceState(null, '', target);
    return visible;
  }

  moreButton.addEventListener('click', () => { shown += STEP; apply(); });
  const empty = h('p', { class: 'empty', text: 'Aucune adresse ne correspond à ces filtres.', hidden: true });

  // ---------- détail : signature, puis « Pourquoi » et version texte repliés ----------
  async function select(row, tr) {
    selectedAddress = row.address;
    tbody.querySelectorAll('tr').forEach((r) => r.classList.remove('selected'));
    if (tr) tr.classList.add('selected');
    const [sig, why] = await Promise.all([
      api('GET', '/api/signature?address=' + encodeURIComponent(row.address) + dateQuery),
      api('GET', '/api/rules/explain?address=' + encodeURIComponent(row.address) + dateQuery),
    ]);
    if (selectedAddress !== row.address) return; // une autre personne a été choisie entre-temps
    detail.replaceChildren(
      h('div', { class: 'detail-head result-detail-head' },
        h('h2', { text: row.displayName }),
        h('p', { class: 'muted small-text' }, row.address,
          row.personId ? [' · ', contextLink({ href: '#/directory?personne=' + encodeURIComponent(row.personId), text: 'Fiche de la personne' })] : null,
          ' · ', h('a', { href: '#/simulator/' + encodeURIComponent(row.address), text: 'Tester avec cette personne' }))),
      previewFrame(sig.data && sig.data.html, { personal: sig.data && sig.data.complement ? row.displayName : null }),
      why.ok ? explanation(why.data, row) : '',
      h('details', { class: 'result-text' }, h('summary', { text: 'Version texte' }),
        h('pre', { class: 'preview-text', text: (sig.data && sig.data.text) || '—' })));
  }

  search.addEventListener('input', () => { shown = STEP; apply(); });
  templateSelect.addEventListener('change', () => { shown = STEP; apply(); });
  ruleSelect.addEventListener('change', () => { shown = STEP; apply(); });

  const warnings = res.data.warnings && res.data.warnings.length ? h('div', { class: 'card' }, h('h3', { text: 'Points d\'attention' }), issuesList(res.data.warnings)) : null;
  main.replaceChildren(head,
    h('div', { class: 'stack result-top' },
      h('div', { class: 'result-toolbar' },
        h('div', { class: 'row result-search' }, search, toggle),
        h('div', { class: 'row result-tools' }, count, exportLink)),
      active,
      changes.length ? h('p', { class: 'small-text muted result-changes' }, 'Signatures temporaires : changements le ',
        changes.flatMap((c, i) => [i ? ', ' : '', h('a', { href: '#/result', class: 'date-link', onclick: (e) => { e.preventDefault(); goDate(c); }, text: frDate(c) })])) : null,
      panel),
    h('div', { class: 'grid-2 result-layout' },
    h('div', { class: 'stack' },
      h('div', { class: 'table-wrap' }, h('table', { class: 'result-table' },
        h('thead', {}, h('tr', {}, h('th', { text: 'Personne' }), h('th', { text: 'Signature' }))),
        tbody)),
      moreButton,
      empty,
      warnings),
    detail));
  const visible = apply();
  if (visible.length) select(visible[0], tbody.querySelector('tr'));
}

// « Pourquoi cette personne reçoit cette signature » (replié) : résumé, liens, verrouillage, puis parcours des
// affectations dans l'ordre de priorité.
function explanation(data, row) {
  const statusClass = { Applied: 'applied', Excluded: 'excluded', NotReached: 'skipped', NotTargeted: 'skipped', Disabled: 'skipped', OutsidePeriod: 'skipped' };
  const links = [];
  if (data.templateId) links.push(contextLink({ href: '#/templates/' + encodeURIComponent(data.templateId), text: 'Modèle « ' + data.signature + ' »' }));
  if (data.ruleId) links.push(contextLink({ href: '#/rules?regle=' + encodeURIComponent(data.ruleId), text: 'Affectation « ' + data.ruleName + ' »' }));
  const lock = row.action === 'NoSignature' ? null : row.lock === 'Enforced'
    ? 'Verrouillage : imposée (la personne ne peut pas la modifier ni en choisir une autre).'
    : 'Verrouillage : modifiable par la personne (la signature est proposée dans Outlook ; elle peut la changer).';
  const why = h('details', { class: 'why', id: 'result-why', open: whyOpen || undefined },
    h('summary', { text: 'Pourquoi cette signature ?' }),
    h('p', { class: 'why-summary', text: data.summary }),
    links.length ? h('p', { class: 'why-links small-text' }, links.map((l, i) => [i ? ' · ' : '', l]).flat()) : null,
    lock ? h('p', { class: 'small-text why-lock', text: lock }) : null,
    h('ol', { class: 'why-steps' }, (data.steps || []).map((s) => h('li', { class: 'why-step ' + (statusClass[s.status] || 'skipped') },
      contextLink({ href: '#/rules?regle=' + encodeURIComponent(s.ruleId), text: 'Priorité ' + s.position + ' — « ' + s.ruleName + ' »', className: 'why-rule' }),
      h('span', { class: 'muted small-text', text: ' — ' + s.signature }),
      h('div', { class: 'small-text', text: s.text })))),
    h('p', { class: 'muted small-text' }, 'Pour changer la priorité ou ajouter une exception : ', contextLink({ href: '#/rules', text: 'écran Affectations' }), '.'));
  why.addEventListener('toggle', () => { whyOpen = why.open; });
  return why;
}
