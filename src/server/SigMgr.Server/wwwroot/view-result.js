import { state, h, api, issuesList, previewFrame, isoToday, frDate, navigate } from './core.js';

// ---------- vue : qui reçoit quoi ----------
// Argument facultatif dans l'adresse : #/result/rule:<id> ou #/result/template:<id> (filtre prérempli).

const filters = { q: '', template: '', rule: '' };

export async function renderResult(main, arg) {
  if (arg && arg.startsWith('rule:')) { filters.rule = arg.slice(5); filters.template = ''; filters.q = ''; }
  if (arg && arg.startsWith('template:')) { filters.template = arg.slice(9); filters.rule = ''; filters.q = ''; }
  const day = state.previewDate || isoToday();
  const dateQuery = '&date=' + day;
  const res = await api('GET', '/api/assignments?' + dateQuery.slice(1));
  const detail = h('div', { class: 'card stack', id: 'result-detail' }, h('p', { class: 'muted', text: 'Cliquez sur une personne pour voir sa signature.' }));
  const dateInput = h('input', { type: 'date', id: 'result-date', value: day });
  dateInput.addEventListener('change', () => { state.previewDate = dateInput.value; navigate(); });
  const changes = (res.data && res.data.scheduledChanges) || [];
  const head = h('div', { class: 'page-head' },
    h('div', {}, h('h1', { text: 'Qui reçoit quoi' }),
      h('p', { class: 'muted', text: 'Résultat des règles actuelles, avant publication. Rien n\'est envoyé tant que vous n\'avez pas publié.' }),
      changes.length ? h('p', { class: 'small-text' }, 'Signatures temporaires : changements le ',
        changes.flatMap((c, i) => [i ? ', ' : '', h('a', { href: '#/result', class: 'date-link', onclick: (e) => { e.preventDefault(); state.previewDate = c; navigate(); }, text: frDate(c) })])) : null),
    h('div', {}, h('label', { for: 'result-date', text: 'À la date du' }), dateInput));
  if (!res.data || !res.data.ok) {
    main.replaceChildren(head, h('div', { class: 'card stack' }, h('h2', { text: 'Corrections nécessaires avant publication' }), issuesList(res.data && res.data.issues)));
    return;
  }

  const rows = res.data.rows;
  const tbody = h('tbody');
  const count = h('span', { class: 'muted small-text', id: 'result-count', 'aria-live': 'polite' });

  // ---------- filtres ----------
  const search = h('input', { type: 'search', id: 'result-search', placeholder: 'Nom ou adresse…', value: filters.q, 'aria-label': 'Rechercher une personne ou une adresse' });
  const templateOptions = new Map();
  const ruleOptions = new Map();
  let hasNone = false;
  for (const row of rows) {
    if (row.action === 'NoSignature') hasNone = true; else templateOptions.set(row.templateId, row.templateName || row.templateId);
    ruleOptions.set(row.ruleId, row.ruleName);
  }
  const byLabel = (a, b) => String(a[1]).localeCompare(String(b[1]), 'fr');
  const templateSelect = h('select', { id: 'result-template', 'aria-label': 'Filtrer par signature' },
    h('option', { value: '', text: 'Toutes les signatures' }),
    [...templateOptions].sort(byLabel).map(([id, name]) => h('option', { value: id, text: name })),
    hasNone ? h('option', { value: 'none', text: 'Aucune signature' }) : null);
  const ruleSelect = h('select', { id: 'result-rule', 'aria-label': 'Filtrer par règle' },
    h('option', { value: '', text: 'Toutes les règles' }),
    [...ruleOptions].sort(byLabel).map(([id, name]) => h('option', { value: id, text: name })));
  templateSelect.value = templateOptions.has(filters.template) || filters.template === 'none' ? filters.template : '';
  ruleSelect.value = ruleOptions.has(filters.rule) ? filters.rule : '';
  const exportLink = h('a', { class: 'button-link', id: 'result-export', text: 'Exporter (Excel)' });
  const reset = h('button', { type: 'button', class: 'small', text: 'Effacer les filtres', onclick: () => { search.value = ''; templateSelect.value = ''; ruleSelect.value = ''; apply(); } });

  const matches = (row) => {
    const q = filters.q.trim().toLocaleLowerCase('fr');
    if (q && !String(row.displayName).toLocaleLowerCase('fr').includes(q) && !String(row.address).toLowerCase().includes(q)) return false;
    if (filters.template === 'none' && row.action !== 'NoSignature') return false;
    if (filters.template && filters.template !== 'none' && row.templateId !== filters.template) return false;
    if (filters.rule && row.ruleId !== filters.rule) return false;
    return true;
  };

  function apply() {
    filters.q = search.value;
    filters.template = templateSelect.value;
    filters.rule = ruleSelect.value;
    let shown = 0;
    tbody.querySelectorAll('tr').forEach((tr, i) => {
      const visible = matches(rows[i]);
      tr.hidden = !visible;
      if (visible) shown++;
    });
    count.textContent = shown === rows.length ? rows.length + ' adresse(s)' : shown + ' adresse(s) sur ' + rows.length;
    const params = new URLSearchParams({ date: day });
    if (filters.q.trim()) params.set('q', filters.q.trim());
    if (filters.template) params.set('template', filters.template);
    if (filters.rule) params.set('rule', filters.rule);
    exportLink.href = '/api/assignments/export?' + params.toString();
    exportLink.setAttribute('download', 'qui-recoit-quoi-' + day + '.csv');
    reset.hidden = !filters.q && !filters.template && !filters.rule;
    empty.hidden = shown > 0;
  }

  const empty = h('p', { class: 'empty', text: 'Aucune adresse ne correspond à ces filtres.', hidden: true });

  // ---------- détail : signature + pourquoi ----------
  for (const row of rows) {
    const tr = h('tr', { class: 'selectable', tabindex: '0' },
      h('td', {}, h('strong', { text: row.displayName }), h('div', { class: 'muted small-text', text: row.address })),
      h('td', { class: 'small-text', text: row.ruleName }),
      h('td', {}, row.action === 'NoSignature' ? h('span', { class: 'pill none', text: 'Aucune signature' }) : row.templateName),
      h('td', {}, row.action === 'NoSignature' ? '' : h('span', { class: 'pill' + (row.lock === 'Enforced' ? ' enforced' : ''), text: row.lock === 'Enforced' ? 'Imposée' : 'Remplie seulement' })));
    const select = async () => {
      tbody.querySelectorAll('tr').forEach((r) => r.classList.remove('selected'));
      tr.classList.add('selected');
      const [sig, why] = await Promise.all([
        api('GET', '/api/signature?address=' + encodeURIComponent(row.address) + dateQuery),
        api('GET', '/api/rules/explain?address=' + encodeURIComponent(row.address) + dateQuery),
      ]);
      detail.replaceChildren(
        h('div', { class: 'detail-head' },
          h('h2', { text: row.displayName + ' — ' + row.address }),
          h('a', { class: 'button-link', href: '#/simulator/' + encodeURIComponent(row.address), text: 'Tester avec cette personne' })),
        previewFrame(sig.data && sig.data.html),
        why.ok ? explanation(why.data) : null,
        h('h3', { text: 'Version texte' }),
        h('pre', { class: 'preview-text', text: (sig.data && sig.data.text) || '—' }));
    };
    tr.addEventListener('click', select);
    tr.addEventListener('keydown', (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); select(); } });
    tbody.append(tr);
  }

  search.addEventListener('input', apply);
  templateSelect.addEventListener('change', apply);
  ruleSelect.addEventListener('change', apply);

  const warnings = res.data.warnings && res.data.warnings.length ? h('div', { class: 'card' }, h('h3', { text: 'Points d\'attention' }), issuesList(res.data.warnings)) : null;
  main.replaceChildren(head, h('div', { class: 'grid-2 result-layout' },
    h('div', { class: 'stack' },
      h('div', { class: 'row result-filters' }, search, templateSelect, ruleSelect, reset),
      h('div', { class: 'row result-tools' }, count, exportLink),
      h('div', { class: 'table-wrap' }, h('table', {},
        h('thead', {}, h('tr', {}, h('th', { text: 'Personne' }), h('th', { text: 'Règle appliquée' }), h('th', { text: 'Modèle' }), h('th', { text: 'Verrouillage' }))),
        tbody)),
      empty,
      warnings),
    detail));
  apply();
  const first = [...tbody.querySelectorAll('tr')].find((tr) => !tr.hidden);
  if (first) first.click();
}

// « Pourquoi cette personne reçoit cette signature » : résumé + parcours des règles dans l'ordre.
function explanation(data) {
  const statusClass = { Applied: 'applied', Excluded: 'excluded', NotReached: 'skipped', NotTargeted: 'skipped', Disabled: 'skipped', OutsidePeriod: 'skipped' };
  return h('details', { class: 'why', id: 'result-why', open: true },
    h('summary', { text: 'Pourquoi cette signature ?' }),
    h('p', { class: 'why-summary', text: data.summary }),
    h('ol', { class: 'why-steps' }, (data.steps || []).map((s) => h('li', { class: 'why-step ' + (statusClass[s.status] || 'skipped') },
      h('strong', { text: 'Règle n° ' + s.position + ' « ' + s.ruleName + ' »' }),
      h('span', { class: 'muted small-text', text: ' — ' + s.signature }),
      h('div', { class: 'small-text', text: s.text })))),
    h('p', { class: 'muted small-text' }, 'Pour changer l\'ordre ou ajouter une exception : ', h('a', { class: 'date-link', href: '#/rules', text: 'écran Règles' }), '.'));
}
