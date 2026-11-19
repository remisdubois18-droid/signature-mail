import { state, h, api, toast, issuesList, groupsFromDirectory, personName, refreshStatus } from './core.js';

// ---------- vue : règles ----------

export async function renderRules(main) {
  const rules = state.rules.map((r) => ({ ...r, target: { ...r.target }, exclusions: r.exclusions || [] }));
  const groups = groupsFromDirectory();
  const people = state.directory;
  const templates = state.templates;
  const issuesBox = h('div');
  const tbody = h('tbody');

  function targetControls(rule) {
    const kind = h('select', {}, h('option', { value: 'All', text: 'Tous les utilisateurs' }), h('option', { value: 'Group', text: 'Un groupe' }), h('option', { value: 'User', text: 'Une personne / adresse' }));
    kind.value = rule.target.kind;
    const valueBox = h('div');
    const drawValue = () => {
      if (rule.target.kind === 'All') { valueBox.replaceChildren(); return; }
      const options = rule.target.kind === 'Group'
        ? groups.map((g) => h('option', { value: g, text: g }))
        : people.map((p) => h('option', { value: p.email, text: personName(p) + ' (' + p.email + ')' }));
      const sel = h('select', {}, h('option', { value: '', text: 'Choisir…' }), options);
      sel.value = rule.target.value || '';
      sel.addEventListener('change', () => { rule.target.value = sel.value; });
      valueBox.replaceChildren(sel);
    };
    kind.addEventListener('change', () => { rule.target.kind = kind.value; rule.target.value = null; drawValue(); });
    drawValue();
    return h('div', { class: 'stack' }, kind, valueBox);
  }

  function draw() {
    rules.sort((a, b) => a.priority - b.priority);
    tbody.replaceChildren(...rules.map((rule, index) => {
      const priority = h('input', { type: 'number', min: 1, value: rule.priority, style: 'width:80px', 'aria-label': 'Priorité' });
      priority.addEventListener('change', () => { rule.priority = Number(priority.value); });
      const name = h('input', { type: 'text', value: rule.name, 'aria-label': 'Nom de la règle' });
      name.addEventListener('input', () => { rule.name = name.value; });
      const action = h('select', { 'aria-label': 'Signature' }, templates.map((t) => h('option', { value: 't:' + t.id, text: t.name })), h('option', { value: 'none', text: '— Aucune signature —' }));
      action.value = rule.action === 'NoSignature' ? 'none' : 't:' + rule.templateId;
      action.addEventListener('change', () => {
        if (action.value === 'none') { rule.action = 'NoSignature'; rule.templateId = null; } else { rule.action = 'ApplyTemplate'; rule.templateId = action.value.slice(2); }
      });
      const lock = h('select', { 'aria-label': 'Verrouillage' }, h('option', { value: 'Enforced', text: 'Imposée' }), h('option', { value: 'FillOnly', text: 'Remplie seulement' }));
      lock.value = rule.lock || 'Enforced';
      lock.addEventListener('change', () => { rule.lock = lock.value; });
      const from = h('input', { type: 'date', value: rule.validFrom || '', 'aria-label': 'Début de la période' });
      const until = h('input', { type: 'date', value: rule.validUntil || '', 'aria-label': 'Fin de la période' });
      from.addEventListener('change', () => { rule.validFrom = from.value || null; });
      until.addEventListener('change', () => { rule.validUntil = until.value || null; });
      const period = h('div', { class: 'period' }, h('span', { class: 'muted small-text', text: 'du' }), from, h('span', { class: 'muted small-text', text: 'au' }), until);
      const enabled = h('input', { type: 'checkbox', checked: rule.enabled !== false, 'aria-label': 'Règle active' });
      enabled.addEventListener('change', () => { rule.enabled = enabled.checked; });
      return h('tr', {},
        h('td', {}, priority),
        h('td', {}, name, rule.exclusions.length ? h('div', { class: 'muted', text: rule.exclusions.length + ' exclusion(s)' }) : ''),
        h('td', {}, targetControls(rule)),
        h('td', {}, action),
        h('td', {}, period),
        h('td', {}, lock),
        h('td', {}, enabled),
        h('td', {}, h('button', { type: 'button', class: 'small danger', 'aria-label': 'Supprimer la règle', onclick: () => { rules.splice(index, 1); draw(); }, text: '✕' })));
    }));
  }

  function add() {
    const used = new Set(rules.map((r) => r.priority));
    let priority = 10;
    while (used.has(priority)) priority += 10;
    rules.push({ id: '', name: 'Nouvelle règle', priority, enabled: true, target: { kind: 'Group', value: groups[0] || null }, exclusions: [], action: 'ApplyTemplate', templateId: templates[0] && templates[0].id, lock: 'Enforced' });
    draw();
  }

  async function save() {
    const r = await api('PUT', '/api/rules', rules);
    if (!r.ok) { toast('Enregistrement impossible.', true); return; }
    state.rules = r.data.rules;
    issuesBox.replaceChildren(issuesList(r.data.issues));
    const errors = (r.data.issues || []).filter((i) => i.severity === 'Error');
    toast(errors.length ? 'Règles enregistrées, mais ' + errors.length + ' erreur(s) empêcheront la publication.' : 'Règles enregistrées.', errors.length > 0);
    await refreshStatus();
  }

  const initial = await api('GET', '/api/rules');
  issuesBox.replaceChildren(issuesList(initial.data && initial.data.issues));
  draw();
  main.replaceChildren(
    h('div', { class: 'page-head' },
      h('div', {}, h('h1', { text: 'Règles' }),
        h('p', { class: 'muted', text: 'Chaque personne reçoit la signature de la première règle qui la concerne, dans l\'ordre des priorités (1 = la plus prioritaire). La règle « Tous les utilisateurs » sert de règle par défaut : gardez-la en dernier.' }),
        h('p', { class: 'muted', text: 'Signature temporaire (salon, congés, campagne…) : indiquez une période ; la règle ne s\'applique que ces jours-là (dates incluses) et la signature habituelle revient ensuite toute seule, sans republier.' })),
      h('div', { class: 'row' }, h('button', { type: 'button', onclick: add, text: '+ Ajouter une règle' }), h('button', { type: 'button', class: 'primary', onclick: save, text: 'Enregistrer les règles' }))),
    h('div', { class: 'table-wrap' }, h('table', {},
      h('thead', {}, h('tr', {}, ['Priorité', 'Nom', 'Pour qui', 'Signature', 'Période (facultatif)', 'Verrouillage', 'Active', ''].map((t) => h('th', { text: t })))),
      tbody)),
    h('div', { class: 'card', style: 'margin-top:16px' }, h('h3', { text: 'Vérifications' }), issuesBox));
}
