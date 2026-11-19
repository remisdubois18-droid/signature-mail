import { state, h, api, issuesList, previewFrame, isoToday, frDate, navigate } from './core.js';

// ---------- vue : qui reçoit quoi ----------

export async function renderResult(main) {
  const day = state.previewDate || isoToday();
  const dateQuery = '&date=' + day;
  const res = await api('GET', '/api/assignments?' + dateQuery.slice(1));
  const detail = h('div', { class: 'card stack' }, h('p', { class: 'muted', text: 'Cliquez sur une personne pour voir sa signature.' }));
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
  for (const row of rows) {
    const tr = h('tr', { class: 'selectable', tabindex: '0' },
      h('td', {}, h('strong', { text: row.displayName }), h('div', { class: 'muted small-text', text: row.address })),
      h('td', { class: 'small-text', text: row.ruleName }),
      h('td', {}, row.action === 'NoSignature' ? h('span', { class: 'pill none', text: 'Aucune signature' }) : row.templateName),
      h('td', {}, row.action === 'NoSignature' ? '' : h('span', { class: 'pill' + (row.lock === 'Enforced' ? ' enforced' : ''), text: row.lock === 'Enforced' ? 'Imposée' : 'Remplie seulement' })));
    const select = async () => {
      tbody.querySelectorAll('tr').forEach((r) => r.classList.remove('selected'));
      tr.classList.add('selected');
      const sig = await api('GET', '/api/signature?address=' + encodeURIComponent(row.address) + dateQuery);
      detail.replaceChildren(
        h('div', { class: 'detail-head' },
          h('h2', { text: row.displayName + ' — ' + row.address }),
          h('a', { class: 'button-link', href: '#/simulator/' + encodeURIComponent(row.address), text: 'Tester avec cette personne' })),
        previewFrame(sig.data && sig.data.html),
        h('h3', { text: 'Version texte' }),
        h('pre', { class: 'preview-text', text: (sig.data && sig.data.text) || '—' }));
    };
    tr.addEventListener('click', select);
    tr.addEventListener('keydown', (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); select(); } });
    tbody.append(tr);
  }

  const warnings = res.data.warnings && res.data.warnings.length ? h('div', { class: 'card' }, h('h3', { text: 'Points d\'attention' }), issuesList(res.data.warnings)) : null;
  main.replaceChildren(head, h('div', { class: 'grid-2' },
    h('div', { class: 'stack' },
      h('div', { class: 'table-wrap' }, h('table', {},
        h('thead', {}, h('tr', {}, h('th', { text: 'Personne' }), h('th', { text: 'Règle appliquée' }), h('th', { text: 'Modèle' }), h('th', { text: 'Verrouillage' }))),
        tbody)),
      warnings),
    detail));
  if (rows.length) tbody.querySelector('tr').click();
}
