// ---------- écran « Destinataires et périodes » (refonte « qui reçoit quoi, d'un coup d'œil ») ----------
// En haut : « À décider » (des personnes dans deux groupes qui ont chacun leur signature : on choisit laquelle, POST
// /api/rules/{id}/action « prioriser »), puis une frise de trois mois (un trait par signature et bannière, aujourd'hui
// marqué). Ensuite une carte par signature : miniature, qui la reçoit (groupes ●, personnes ◆), exceptions barrées,
// quand (dates, jours de la semaine), nombre de personnes, « Changer qui la reçoit », « Changer les dates ». Pas d'ordre à
// gérer : la plus précise l'emporte (personne nommée > groupe > tout le personnel ; pendant ses dates ou ses jours, une
// campagne passe avant ; les comptes sans signature le restent) — calculé par la console. Bannières (elles s'empilent)
// et brouillons à part.
// Formulaire « Donner une signature à des personnes » : signature, pour qui (groupes, personnes, exceptions), quand
// (dates incluses, jours de la semaine), vérification sur la saisie (qui a déjà une autre signature, qui garde une
// signature plus précise, égalités à décider, avant / pendant / après), puis « Enregistrer pour plus tard » (brouillon) ou
// « Enregistrer » (prête à envoyer). Enregistrer n'envoie jamais rien aux PC : l'envoi reste un geste explicite.
// Une ligne est enregistrée seule (PUT /api/rules/{id}).
import {
  state, h, api, icon, notify, issuesList, debounce, isoToday, loadAll, refreshStatus, publishNow, session,
  setLeaveGuard, contextLink, goWithReturn, choiceDialog, emptyState, pageHeader, helpTip, previewFrame, showAssets, personName,
} from './core.js';
import {
  ruleSentence, ruleState, stateBadge, stampText, audiencePicker, periodPicker, templateName, ruleLabel, plural,
  targetsOf, dayTextAuto, dayText, longDayText, addDays, personalExampleHtml, ruleDays, daysText, ruleWhenText, messagesText, messagesPicker, weekdaysPicker, templateOf, removesImages, personByKey,
} from './ui-commun.js';
import { autoName, isAddition, bannerTemplateIds, editHref, isCampaign } from './ui-affectations-text.js';
import { renumbered, asLive, coverageFor, gapView, overlapView, compareRules, changesView, timelineFor, timelineView, checkDates } from './ui-affectations-checks.js';
import { liveSignatureRules, stopRule, resumeRule, deleteRule, duplicateRule, ruleAction, NEXT_SEND } from './ui-affectations-actions.js';

const clone = (r) => JSON.parse(JSON.stringify(r));
const byPriority = (a, b) => (a.priority - b.priority) || (a.id < b.id ? -1 : a.id > b.id ? 1 : 0);
const href = (id) => '#/campagne/' + encodeURIComponent(id);

export async function renderRules(main, detail, params) {
  const p = params || new URLSearchParams();
  if (p.get('regle') || p.get('nouvelle')) return renderForm(main, p);
  return renderList(main, p);
}

async function currentUserId() {
  const s = await session();
  return s && s.user ? s.user.id : null;
}

// Menu « ⋯ » d'une ligne (actions secondaires). items : [{ label, onClick, danger }].
function moreMenu(label, items) {
  const menu = h('details', { class: 'more-menu' },
    h('summary', { 'aria-label': 'Autres actions pour « ' + label + ' »', title: 'Autres actions' }, h('span', { 'aria-hidden': 'true', text: '⋯' })),
    h('div', { class: 'menu-items', role: 'menu' }, items.filter(Boolean).map((it) => h('button', {
      type: 'button', role: 'menuitem', class: 'menu-item' + (it.danger ? ' danger' : ''), text: it.label,
      onclick: (e) => { e.target.closest('details').open = false; it.onClick(); },
    }))));
  menu.addEventListener('keydown', (e) => { if (e.key === 'Escape' && menu.open) { e.stopPropagation(); menu.open = false; menu.querySelector('summary').focus(); } });
  return menu;
}

// =====================================================================================================================
// LISTE
// =====================================================================================================================

async function renderList(main, params) {
  const today = isoToday();
  const recent = params.get('enregistree');
  const [travauxRes, me, conflictsRes, overviewRes] = await Promise.all([api('GET', '/api/travaux'), currentUserId(), api('GET', '/api/rules/conflicts'), api('GET', '/api/templates/overview')]);
  // Miniatures des signatures et bannières (calculées par la console pour une personne exemple).
  thumbs = new Map(overviewRes.ok && Array.isArray(overviewRes.data) ? overviewRes.data.map((t) => [t.id, t]) : []);
  const travaux = travauxRes.ok && travauxRes.data ? travauxRes.data : { drafts: [], campaigns: [] };
  // Nombre de personnes (premier jour utile) et type (bannière, image, signature) des campagnes et brouillons.
  const lines = new Map([...(travaux.drafts || []), ...(travaux.campaigns || [])].map((l) => [l.rule.id, l]));
  const sentState = (r) => ruleState(r, state.ruleStates[r.id], today);
  const conflicts = conflictsRes.ok && conflictsRes.data && Array.isArray(conflictsRes.data.conflicts) ? conflictsRes.data.conflicts : [];

  const saved = liveSignatureRules();
  let summary = new Map(); // id → bilan (nombre de personnes à la date de référence)
  const live = h('div', { class: 'sr-only', 'aria-live': 'polite', id: 'rules-live' });
  const issuesBox = h('div', { id: 'rules-issues' });
  const refresh = async () => { await loadAll(); await renderList(main, new URLSearchParams()); };
  const isOver = (r) => ['terminee', 'arretee'].includes(sentState(r));

  // ---------- nombre de personnes ----------

  const peopleText = (n, rule) => (rule.action === 'NoSignature' ? plural(n, 'compte', 'comptes') : plural(n, 'personne', 'personnes'));

  // « 44 personnes pendant les dates » : ouvre « Signature de chacun » filtré, à la date de référence.
  function countCell(rule) {
    const s = summary.get(rule.id);
    if (!s) return h('span', { class: 'sig-card-count muted small-text', text: 'calcul…' });
    if (rule.enabled === false) return h('span', { class: 'sig-card-count muted small-text', text: 'concernerait ' + plural(s.population, 'personne', 'personnes') });
    const ref = s.referenceDate;
    const when = s.state === 'upcoming' ? 'pendant les dates' : s.state === 'ended' ? 'au dernier jour' : ruleDays(rule).length ? daysText(rule.days) : null;
    if (!s.applied) {
      return h('span', { class: 'sig-card-count muted small-text', 'data-count': '0', title: 'Aujourd\'hui, une signature plus précise passe avant pour les personnes concernées (ou personne n\'est concerné).' },
        rule.action === 'NoSignature' ? 'aucun compte aujourd\'hui' : 'personne aujourd\'hui', when ? h('span', { class: 'assign-when', text: when }) : null);
    }
    return contextLink({
      href: '#/result/rule:' + encodeURIComponent(rule.id) + (ref !== today ? '?date=' + ref : ''), text: peopleText(s.applied, rule), className: 'sig-card-count assign-who',
      attrs: { 'data-count': String(s.applied), title: 'Voir ces personnes et leur signature' },
      children: when ? [' ', h('span', { class: 'assign-when', text: when })] : [],
    });
  }

  // Bannière (ou brouillon) : nombre calculé par la console au premier jour utile.
  function travauxCount(rule, { draft = false } = {}) {
    const line = lines.get(rule.id);
    if (!line) return h('span', { class: 'sig-card-count' });
    const text = (draft ? 'concernerait ' : '') + plural(line.audience, 'personne', 'personnes');
    if (draft) return h('span', { class: 'sig-card-count muted small-text', text });
    const ref = rule.validFrom && rule.validFrom > today ? rule.validFrom : null;
    return contextLink({
      href: '#/result/rule:' + encodeURIComponent(rule.id) + (ref ? '?date=' + ref : ''), text, className: 'sig-card-count assign-who',
      attrs: { 'data-count': String(line.audience), title: 'Voir ces personnes et leur signature' },
      children: ref ? [' ', h('span', { class: 'assign-when', text: 'pendant les dates' })] : [],
    });
  }

  const refreshSummary = async () => {
    if (!saved.length) return;
    const r = await api('POST', '/api/rules/summary', { rules: renumbered(saved), date: today });
    if (!r.ok || !Array.isArray(r.data)) return;
    summary = new Map(r.data.map((s) => [saved[s.index].id, s]));
    main.querySelectorAll('.sig-card[data-layer="signature"]').forEach((card) => {
      const rule = saved.find((x) => x.id === card.dataset.ruleId);
      const old = card.querySelector('.sig-card-count');
      if (rule && old) old.replaceWith(countCell(rule));
    });
  };

  // ---------- une carte par signature ----------

  const actionItems = (rule, kind) => [
    isCampaign(rule) ? { label: 'Voir la fiche (avant, pendant, après)', onClick: () => goWithReturn(href(rule.id)) } : null,
    isAddition(rule) ? { label: 'Modifier', onClick: () => goWithReturn(editHref(rule, kind)) } : { label: 'Modifier tout', onClick: () => goWithReturn(editHref(rule)) },
    { label: 'Dupliquer', onClick: () => duplicateRule(rule) },
    rule.enabled === false ? { label: 'Reprendre', onClick: async () => { if ((await resumeRule(rule) || {}).ok) refresh(); } } : { label: 'Arrêter', onClick: async () => { if ((await stopRule(rule) || {}).ok) refresh(); } },
    { label: 'Supprimer', danger: true, onClick: async () => { if ((await deleteRule(rule) || {}).ok) refresh(); } },
  ];

  function signatureCard(rule) {
    const st = sentState(rule);
    const kind = kindOf(rule);
    const edit = (step) => '#/rules?regle=' + encodeURIComponent(rule.id) + '&etape=' + step;
    const sentence = ruleSentence(rule, { className: 'assign-sentence rule-sentence sr-only' });
    const title = cardTitle(rule);
    const showName = nameAdds(rule, title);
    const showState = !(st === 'active' && !rule.validFrom && !rule.validUntil);
    return h('li', { class: 'sig-card kind-' + kind + ' state-' + st + (rule.id === recent ? ' recent' : ''), 'data-rule-id': rule.id, 'data-layer': 'signature' },
      cardThumb(rule),
      h('div', { class: 'sig-card-body' },
        h('div', { class: 'sig-card-head' },
          h('div', { class: 'sig-card-titles' },
            h('h3', { class: 'sig-card-title', text: title }),
            showName ? h('p', { class: 'sig-card-name assign-name', text: ruleLabel(rule) }) : h('span', { class: 'assign-name', hidden: true, text: ruleLabel(rule) })),
          h('div', { class: 'sig-card-badges' }, showState ? stateBadge(st) : null, countCell(rule))),
        sentence,
        facts(rule),
        cardNote(rule),
        h('div', { class: 'sig-card-actions' },
          contextLink({ href: edit('qui'), text: 'Changer qui la reçoit', className: 'btn-link small', attrs: { 'aria-label': 'Changer qui reçoit « ' + ruleLabel(rule) + ' »' } }),
          contextLink({ href: edit('quand'), text: rule.validFrom || rule.validUntil || ruleDays(rule).length ? 'Changer les dates' : 'Ajouter des dates ou des jours', className: 'btn-link small', attrs: { 'aria-label': 'Changer les dates de « ' + ruleLabel(rule) + ' »' } }),
          moreMenu(ruleLabel(rule), actionItems(rule)))));
  }

  function bannerCard(rule) {
    const st = sentState(rule);
    const kind = (lines.get(rule.id) || {}).kind;
    const showState = !(st === 'active' && !rule.validFrom && !rule.validUntil);
    return h('li', { class: 'sig-card banner-card kind-banner state-' + st + (rule.id === recent ? ' recent' : ''), 'data-rule-id': rule.id, 'data-layer': 'addition' },
      cardThumb(rule),
      h('div', { class: 'sig-card-body' },
        h('div', { class: 'sig-card-head' },
          h('div', { class: 'sig-card-titles' },
            h('h3', { class: 'sig-card-title', text: templateName(rule.templateId) }),
            nameAdds(rule, templateName(rule.templateId)) ? h('p', { class: 'sig-card-name assign-name', text: ruleLabel(rule) }) : h('span', { class: 'assign-name', hidden: true, text: ruleLabel(rule) })),
          h('div', { class: 'sig-card-badges' }, showState ? stateBadge(st) : null, isOver(rule) ? null : travauxCount(rule))),
        ruleSentence(rule, { className: 'assign-sentence rule-sentence sr-only' }),
        facts(rule, { addedFor: true }),
        h('div', { class: 'sig-card-actions' },
          contextLink({ href: editHref(rule, kind), text: 'Changer qui la reçoit', className: 'btn-link small', attrs: { 'aria-label': 'Changer qui reçoit la bannière « ' + ruleLabel(rule) + ' »' } }),
          contextLink({ href: href(rule.id), text: 'Changer les dates', className: 'btn-link small', attrs: { 'aria-label': 'Changer les dates de la bannière « ' + ruleLabel(rule) + ' »' } }),
          moreMenu(ruleLabel(rule), actionItems(rule, kind)))));
  }

  // ---------- rubrique « À décider » : deux groupes donnent chacun une signature aux mêmes personnes ----------

  const byId = new Map(state.rules.map((r) => [r.id, r]));
  function conflictItem(c) {
    const first = c.first || {}; const second = c.second || {};
    const choose = async (winner, loser) => {
      const rule = byId.get(winner.id);
      const r = await ruleAction(rule || { id: winner.id }, 'prioriser', { over: loser.id });
      if (!r.ok) { notify('Choix non enregistré : ' + r.message, { kind: 'error' }); return; }
      notify('C\'est noté : ces personnes recevront « ' + winner.signature + ' ». ' + NEXT_SEND, { kind: 'success', timeout: 10000 });
      await refresh();
    };
    const option = (winner, loser) => h('button', {
      type: 'button', class: 'decide-choice' + (c.winner === winner.id ? ' current' : ''), 'data-rule-id': winner.id,
      onclick: () => choose(winner, loser),
    }, h('strong', { text: '« ' + winner.signature + ' »' }), winner.name && winner.name !== winner.signature ? h('span', { class: 'small-text muted block', text: winner.name }) : null,
    c.winner === winner.id ? h('span', { class: 'small-text block decide-now', text: 'pour l\'instant' }) : null);
    const people = c.people || [];
    return h('li', { class: 'decide-item' },
      h('p', { class: 'decide-text' }, h('strong', { text: c.text || (plural(c.count, 'personne est concernée', 'personnes sont concernées') + ' par deux signatures.') })),
      h('p', { class: 'small-text', text: 'Elles reçoivent :' }),
      h('div', { class: 'decide-choices' }, option(first, second), option(second, first)),
      people.length ? h('details', { class: 'check-details' }, h('summary', { text: 'Voir ces personnes' }),
        h('ul', { class: 'check-list' }, people.map((p) => h('li', {}, contextLink({ href: '#/directory?personne=' + encodeURIComponent(p.id), text: p.name, className: 'person-link' }), h('span', { class: 'muted small-text', text: ' ' + (p.email || '') })))),
        c.count > people.length ? h('p', { class: 'muted small-text', text: '… et ' + (c.count - people.length) + ' autres.' }) : null) : null);
  }
  const decideBox = conflicts.length ? h('section', { class: 'card stack decide-box', id: 'rules-conflicts', 'aria-labelledby': 'decide-title' },
    h('h2', { id: 'decide-title' }, icon('alert'), h('span', { text: 'À décider' })),
    h('p', { class: 'small-text', text: 'Ces personnes sont dans deux groupes qui ont chacun leur signature : choisissez celle qu\'elles reçoivent. En attendant, elles reçoivent celle marquée « pour l\'instant ».' }),
    h('ol', { class: 'decide-list' }, conflicts.map(conflictItem))) : null;

  // ---------- rubriques ----------

  const current = saved.filter((r) => !isOver(r)).sort(byStrength);
  const past = saved.filter(isOver);
  const list = h('ol', { class: 'sig-cards assign-list', id: 'assign-list', 'aria-label': 'Signatures : chaque personne en reçoit une' }, current.map(signatureCard));
  if (!current.length) list.replaceChildren(h('li', {}, emptyState({ icon: 'rules', text: 'Personne ne reçoit encore de signature de l\'organisation.' })));
  const signatureSection = h('section', { class: 'rules-section', id: 'signatures', 'aria-labelledby': 'signatures-title' },
    h('div', { class: 'section-head' },
      h('div', {}, h('h2', { id: 'signatures-title', text: 'Signatures' }),
        h('p', { class: 'muted small-text', id: 'rules-precedence' }, 'Chaque personne en reçoit une. Si plusieurs la concernent, ', h('strong', { text: 'la plus précise l\'emporte' }),
          ' : une personne nommée passe avant son groupe, un groupe avant tout le personnel ; pendant ses dates ou ses jours, une campagne passe avant la signature habituelle ; pour les messages internes (ou vers l\'extérieur), la signature prévue pour eux passe avant.')),
      h('div', { class: 'row' }, contextLink({ href: '#/result', text: 'Voir la signature de chaque personne', className: 'btn-link', attrs: { id: 'rules-result' } }))),
    list,
    past.length ? h('details', { class: 'fold past-fold', id: 'signature-past' }, h('summary', { text: 'Terminées ou arrêtées (' + past.length + ')' }), h('ol', { class: 'sig-cards assign-list' }, past.map(signatureCard))) : null);

  const banners = state.rules.filter((r) => isAddition(r) && !r.draft);
  const currentBanners = banners.filter((r) => !isOver(r)).sort((a, b) => String(a.validFrom || '').localeCompare(String(b.validFrom || '')));
  const pastBanners = banners.filter(isOver);
  const bannerSection = h('section', { class: 'rules-section', id: 'banners', 'aria-labelledby': 'banners-title' },
    h('div', { class: 'section-head' },
      h('div', {}, h('h2', { id: 'banners-title', text: 'Bannières sous la signature' }),
        h('p', { class: 'muted small-text', text: 'Elles s\'ajoutent sous la signature de chacun, sans la remplacer ; plusieurs peuvent s\'empiler.' })),
      h('div', { class: 'row' },
        h('a', { class: 'btn-link', href: '#/banniere', id: 'banner-new' }, icon('plus'), h('span', { text: 'Ajouter une bannière' })),
        h('a', { class: 'btn-link', href: '#/image' }, icon('image'), h('span', { text: 'Retirer ou remplacer une image' })))),
    currentBanners.length ? h('ol', { class: 'sig-cards assign-list', id: 'banner-list' }, currentBanners.map(bannerCard)) : h('p', { class: 'muted empty-line', id: 'banner-empty', text: 'Aucune bannière en cours ni programmée.' }),
    pastBanners.length ? h('details', { class: 'fold past-fold', id: 'banner-past' }, h('summary', { text: 'Terminées ou arrêtées (' + pastBanners.length + ')' }), h('ol', { class: 'sig-cards assign-list' }, pastBanners.map(bannerCard))) : null);

  // ---------- rubrique « Brouillons » ----------

  const drafts = state.rules.filter((r) => r.draft).sort((a, b) => String((state.ruleStamps[b.id] || {}).atUtc || '').localeCompare(String((state.ruleStamps[a.id] || {}).atUtc || '')));
  const draftRow = (rule) => {
    const phrase = ruleSentence(rule, { className: 'assign-sentence rule-sentence' });
    const kind = (lines.get(rule.id) || {}).kind;
    const stamp = stampText(state.ruleStamps[rule.id], { currentUserId: me });
    const what = isAddition(rule) ? (kind === 'image' ? 'Image' : 'Bannière') : 'Signature';
    return h('li', { class: 'assign-row draft-row state-brouillon' + (rule.id === recent ? ' recent' : ''), 'data-rule-id': rule.id },
      h('span', { class: 'assign-rank banner-icon', 'aria-hidden': 'true' }, icon('draft')),
      h('div', { class: 'assign-main' }, phrase,
        h('p', { class: 'assign-sub' }, stateBadge('brouillon'), h('span', { class: 'draft-kind', text: what }),
          nameAdds(rule, phrase.textContent) ? [h('span', { class: 'sep', 'aria-hidden': 'true', text: ' · ' }), h('span', { class: 'assign-name', text: ruleLabel(rule) })] : h('span', { class: 'assign-name', hidden: true, text: ruleLabel(rule) }),
          stamp ? [h('span', { class: 'sep', 'aria-hidden': 'true', text: ' · ' }), h('span', { class: 'assign-stamp', text: stamp.charAt(0).toUpperCase() + stamp.slice(1) })] : null)),
      h('div', { class: 'assign-who-cell' }, travauxCount(rule, { draft: true })),
      h('div', { class: 'assign-actions' },
        contextLink({ href: editHref(rule, kind), text: 'Reprendre', className: 'btn-link', attrs: { 'aria-label': 'Reprendre le brouillon « ' + ruleLabel(rule) + ' »' } }),
        moreMenu(ruleLabel(rule), [
          isCampaign(rule) ? { label: 'Voir la fiche', onClick: () => goWithReturn(href(rule.id)) } : null,
          { label: 'Supprimer le brouillon', danger: true, onClick: async () => { if ((await deleteRule(rule) || {}).ok) refresh(); } },
        ])));
  };
  const draftSection = h('section', { class: 'rules-section', id: 'drafts', 'aria-labelledby': 'drafts-title' },
    h('div', { class: 'section-head' }, h('div', {}, h('h2', { id: 'drafts-title', text: 'Brouillons' }),
      h('p', { class: 'muted small-text', text: 'Gardés pour plus tard : rien n\'est envoyé aux PC, même quand un collègue envoie ses changements.' }))),
    drafts.length ? h('ol', { class: 'assign-list', id: 'draft-list' }, drafts.map(draftRow)) : h('p', { class: 'muted empty-line', id: 'draft-empty', text: 'Aucun brouillon.' }));

  // ---------- en haut : ce qui vient d'être enregistré, ce qui attend l'envoi ----------

  const ready = state.rules.filter((r) => !r.draft && ['new', 'changed'].includes(state.ruleStates[r.id]));
  const status = h('p', { class: 'rules-status small-text', id: 'rules-status' },
    ready.length ? [icon('clock'), h('span', { text: plural(ready.length, 'changement prêt', 'changements prêts') + ' à envoyer : ' + (ready.length > 1 ? 'ils partiront' : 'il partira') + ' au prochain envoi aux PC. ' })]
      : [icon('ok'), h('span', { text: 'Tout ce qui est prêt a été envoyé aux PC. ' })],
    drafts.length ? h('a', { href: '#drafts', class: 'status-link', onclick: (e) => { e.preventDefault(); draftSection.scrollIntoView({ block: 'start' }); }, text: plural(drafts.length, 'brouillon gardé', 'brouillons gardés') + ' pour plus tard' }) : null);
  const doneBox = recentNotice(recent);

  const issues = (await api('GET', '/api/rules')).data;
  const items = ((issues && issues.issues) || []).map((i) => ({ severity: i.severity, message: i.message, subject: i.ruleId && byId.has(i.ruleId) ? '« ' + ruleLabel(byId.get(i.ruleId)) + ' »' : 'Destinataires' }));
  issuesBox.replaceChildren(items.length ? h('section', { class: 'card stack rules-issues', 'aria-labelledby': 'rules-issues-title' }, h('h2', { id: 'rules-issues-title', text: 'À vérifier' }), issuesList(items)) : '');

  main.replaceChildren(h('div', { class: 'dest-screen stack' },
    pageHeader({
      title: 'Destinataires et périodes',
      description: 'Qui reçoit quelle signature, et quand. Rien ne part aux PC sans « Envoyer aux PC ».',
      actions: [h('a', { class: 'btn-link primary', id: 'rule-new', href: '#/rules?nouvelle=1' }, icon('plus'), h('span', { text: 'Donner une signature à des personnes' }))],
      help: [
        'Chaque carte est une signature : qui la reçoit (groupes ●, personnes ◆), les exceptions (barrées) et quand. Si une personne est concernée par plusieurs signatures, la plus précise l\'emporte : une personne nommée passe avant son groupe, un groupe avant tout le personnel. Pendant ses dates (ou ses jours de la semaine), une campagne passe avant la signature habituelle. Les comptes « sans signature » restent toujours sans signature.',
        'Seul cas où l\'on vous demande de choisir : des personnes dans deux groupes qui ont chacun leur signature. Le choix apparaît dans « À décider ».',
        'Les bannières s\'ajoutent sous la signature de chacun, sans la remplacer ; plusieurs peuvent s\'empiler.',
        'Dates incluses : le lendemain du dernier jour, chacun retrouve sa signature habituelle tout seul. Jours de la semaine : les autres jours, chacun reçoit sa signature habituelle.',
        'Messages internes : quand tous les destinataires sont dans l\'organisation (domaines listés dans Réglages). Dès qu\'un destinataire est extérieur, c\'est la signature pour l\'extérieur qui part. Dans Outlook, la personne voit sa signature habituelle en écrivant ; le changement se fait à l\'envoi.',
        'Enregistrer n\'envoie rien : les changements « Prêt à envoyer » partent au prochain envoi aux PC ; les brouillons ne partent jamais tant que vous ne les envoyez pas vous-même.',
      ],
    }),
    doneBox, status, issuesBox, decideBox,
    scheduleView([...current, ...currentBanners], today),
    signatureSection, bannerSection, draftSection, live));
  refreshSummary();
  if (recent) {
    const li = main.querySelector('[data-rule-id="' + CSS.escape(recent) + '"]');
    if (li) { li.scrollIntoView({ block: 'center' }); }
    const focus = doneBox && doneBox.querySelector('button, a');
    if (focus) focus.focus({ preventScroll: true });
    history.replaceState(null, '', '#/rules');
  }
}

// ---------- briques des cartes ----------

// Type d'une carte (couleur) : signature habituelle, campagne (dates ou jours), messages internes ou externes,
// signature personnelle, aucune, bannière.
function kindOf(rule) {
  if (isAddition(rule)) return 'banner';
  if (rule.action === 'NoSignature') return 'none';
  if (rule.messages) return 'messages';
  if (rule.action === 'KeepPersonal') return 'personal';
  return rule.validFrom || rule.validUntil || ruleDays(rule).length ? 'campaign' : 'signature';
}

// Niveau de précision d'une carte (ordre d'affichage, du plus large au plus précis) : tout le personnel, groupes,
// personnes nommées, puis campagnes (dates ou jours), puis messages internes ou externes, puis comptes sans signature.
function levelOf(rule) {
  if (rule.action === 'NoSignature') return 5;
  if (rule.messages) return 4;
  if (rule.validFrom || rule.validUntil || ruleDays(rule).length) return 3;
  const targets = targetsOf(rule);
  if (!targets.length || targets.some((t) => t.kind === 'All')) return 0;
  return targets.some((t) => t.kind === 'Group') ? 1 : 2;
}

function byStrength(a, b) {
  return (levelOf(a) - levelOf(b)) || String(a.validFrom || '').localeCompare(String(b.validFrom || '')) || ruleLabel(a).localeCompare(ruleLabel(b), 'fr');
}

function cardTitle(rule) {
  if (rule.action === 'NoSignature') return 'Pas de signature';
  if (rule.action === 'KeepPersonal') return 'Chacun garde sa signature';
  return rule.templateId ? templateName(rule.templateId) : 'Signature à choisir';
}

// Le nom n'est montré que s'il apporte quelque chose : « Direction » sous « Signature Direction » serait un doublon.
function nameAdds(rule, shownText) {
  const fold = (t) => String(t || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
  const words = (t) => fold(t).split(/[^a-z0-9]+/).filter(Boolean);
  const said = new Set(words(shownText));
  return !words(ruleLabel(rule)).every((w) => said.has(w));
}

// Miniature : la signature (ou la bannière sous un exemple de signature personnelle) ; aucun script possible.
let thumbs = new Map();
function cardThumb(rule) {
  if (rule.action === 'NoSignature' && !isAddition(rule)) return h('div', { class: 'sig-card-thumb sig-card-thumb-empty', 'aria-hidden': 'true' }, h('span', { text: 'Aucune signature ajoutée' }));
  if (rule.action === 'KeepPersonal' && !isAddition(rule)) return h('div', { class: 'sig-card-thumb', 'aria-hidden': 'true' }, thumbFrame(personalExampleHtml(), 'Exemple de signature personnelle'));
  const t = thumbs.get(rule.templateId) || templateOf(rule.templateId);
  if (!t || !t.thumbnail) return h('div', { class: 'sig-card-thumb sig-card-thumb-empty', 'aria-hidden': 'true' }, h('span', { text: removesImages(t) ? 'Image retirée de la signature de chacun' : 'Aperçu indisponible' }));
  const html = isAddition(rule) && t.addition !== undefined && t.addition !== null ? personalExampleHtml() + t.addition : t.thumbnail;
  return h('div', { class: 'sig-card-thumb', 'aria-hidden': 'true' }, thumbFrame(html, 'Miniature de ' + (t.name || t.id)));
}

function thumbFrame(html, title) {
  const doc = '<!doctype html><html><head><meta charset="utf-8"></head><body style="margin:10px;background:#fff;font-family:Arial,sans-serif">' + showAssets(html) + '</body></html>';
  return h('iframe', { sandbox: 'allow-same-origin', srcdoc: doc, tabindex: '-1', title, loading: 'lazy' });
}

// Pastilles : groupes ●, personnes ◆, tout le personnel ; exceptions barrées.
function chip(t, { except = false } = {}) {
  if (!t || t.kind === 'All') return h('span', { class: 'chip chip-all', text: 'Tout le personnel' });
  if (t.kind === 'Group') return h('span', { class: 'chip chip-group' + (except ? ' chip-except' : '') }, h('span', { class: 'chip-mark', 'aria-hidden': 'true', text: '●' }), h('span', { text: 'Groupe ' + (t.value || '…') }));
  const p = personByKey(t.value);
  return h('span', { class: 'chip chip-person' + (except ? ' chip-except' : '') }, h('span', { class: 'chip-mark', 'aria-hidden': 'true', text: '◆' }), h('span', { text: p ? personName(p) : (t.value || '…') }));
}

function facts(rule, { addedFor = false } = {}) {
  const targets = targetsOf(rule);
  const except = rule.exclusions || [];
  const when = ruleWhenText(rule);
  return h('dl', { class: 'sig-card-facts' },
    h('div', {}, h('dt', { text: rule.action === 'NoSignature' && !addedFor ? 'Pour' : addedFor ? 'Ajoutée pour' : 'Reçue par' }),
      h('dd', { class: 'chips' }, (targets.length ? targets : [{ kind: 'All' }]).map((t) => chip(t)))),
    except.length ? h('div', {}, h('dt', { text: 'Sauf' }), h('dd', { class: 'chips' }, except.map((t) => chip(t, { except: true })))) : null,
    h('div', {}, h('dt', { text: 'Quand' }), h('dd', { class: 'sig-card-when', text: when ? capitalize(when) : 'Tout le temps' })),
    rule.messages ? h('div', {}, h('dt', { text: 'Messages' }), h('dd', { class: 'sig-card-messages', text: rule.messages === 'Internal' ? 'Internes seulement (tous les destinataires dans l\'organisation)' : 'Vers l\'extérieur seulement (au moins un destinataire extérieur)' })) : null,
    rule.lock === 'FillOnly' && rule.action === 'ApplyTemplate' ? h('div', {}, h('dt', { text: 'Modifiable' }), h('dd', { text: 'Oui, par la personne' })) : null);
}

const capitalize = (t) => t.charAt(0).toUpperCase() + t.slice(1);

function cardNote(rule) {
  if (rule.action === 'NoSignature') return null;
  if (rule.messages === 'Internal') return h('p', { class: 'sig-card-note small-text muted', text: 'Pour les messages vers l\'extérieur (au moins un destinataire extérieur), ces personnes reçoivent leur signature habituelle. Le changement se fait à l\'envoi.' });
  if (rule.messages === 'External') return h('p', { class: 'sig-card-note small-text muted', text: 'Entre collègues (tous les destinataires dans l\'organisation), ces personnes reçoivent leur signature habituelle. Le changement se fait à l\'envoi.' });
  const dated = rule.validFrom || rule.validUntil;
  const days = ruleDays(rule).length;
  if (!dated && !days) return null;
  const text = dated && days ? 'En dehors de ces dates et de ces jours, ces personnes reçoivent leur signature habituelle.'
    : dated ? 'Avant et après ces dates, ces personnes reçoivent leur signature habituelle.'
      : 'Les autres jours, ces personnes reçoivent leur signature habituelle.';
  return h('p', { class: 'sig-card-note small-text muted', text });
}

// ---------- frise : trois mois, un trait par signature et par bannière, aujourd'hui marqué ----------

const MONTH_NAMES = ['Janvier', 'Février', 'Mars', 'Avril', 'Mai', 'Juin', 'Juillet', 'Août', 'Septembre', 'Octobre', 'Novembre', 'Décembre'];
const toUtc = (iso) => { const [y, m, d] = String(iso).split('-').map(Number); return Date.UTC(y, m - 1, d); };
const DAY_MS = 86400000;

function scheduleView(rules, today) {
  if (!rules.length) return null;
  const [y, m] = today.split('-').map(Number);
  const start = Date.UTC(y, m - 1, 1);
  const end = Date.UTC(y, m + 2, 0); // dernier jour du troisième mois
  const total = (end - start) / DAY_MS + 1;
  const pct = (ms) => Math.max(0, Math.min(100, ((ms - start) / DAY_MS) / total * 100));
  const months = [0, 1, 2].map((i) => {
    const first = Date.UTC(y, m - 1 + i, 1);
    const last = Date.UTC(y, m + i, 0);
    const cell = h('span', { class: 'schedule-month', text: MONTH_NAMES[new Date(first).getUTCMonth()] });
    cell.style.left = pct(first) + '%';
    cell.style.width = (pct(last + DAY_MS) - pct(first)) + '%';
    return cell;
  });
  const shortDay = (iso) => { const d = new Date(toUtc(iso)); return d.getUTCDate() + ' ' + MONTH_NAMES[d.getUTCMonth()].slice(0, 4).toLowerCase().replace(/\.$/, '') + '.'; };
  const rows = rules.map((rule) => {
    const from = rule.validFrom ? toUtc(rule.validFrom) : null;
    const until = rule.validUntil ? toUtc(rule.validUntil) : null;
    const days = ruleDays(rule);
    const label = isAddition(rule) ? 'Bannière « ' + templateName(rule.templateId) + ' »' : cardTitle(rule) + (nameAdds(rule, cardTitle(rule)) ? ' — ' + ruleLabel(rule) : '');
    const span = from && until ? shortDay(rule.validFrom) + ' → ' + shortDay(rule.validUntil) : from ? 'à partir du ' + shortDay(rule.validFrom) : until ? 'jusqu\'au ' + shortDay(rule.validUntil) : 'Tout le temps';
    const when = (days.length ? (from || until ? span + ', ' : '') + days.map((d) => d.short.toLowerCase() + '.').join(' ') : span)
      + (rule.messages === 'Internal' ? ' · messages internes' : rule.messages === 'External' ? ' · vers l\'extérieur' : '');
    const outside = (until !== null && until < start) || (from !== null && from > end);
    const bar = h('span', { class: 'schedule-bar kind-' + kindOf(rule) + (days.length ? ' bar-days' : ''), title: label + ' : ' + ([ruleWhenText(rule), messagesText(rule)].filter(Boolean).join(', ') || 'tout le temps') }, h('span', { class: 'schedule-bar-text', text: when }));
    const left = pct(from === null ? start : from);
    const right = pct(until === null ? end + DAY_MS : until + DAY_MS);
    bar.style.left = left + '%';
    bar.style.width = Math.max(1.5, right - left) + '%';
    return h('li', { class: 'schedule-row', 'data-rule-id': rule.id },
      h('span', { class: 'schedule-label', text: label }),
      h('span', { class: 'schedule-track' }, outside ? h('span', { class: 'schedule-later small-text muted', text: from > end ? 'à partir du ' + dayTextAuto(rule.validFrom) : '' }) : bar,
        h('span', { class: 'sr-only', text: ' : ' + (ruleWhenText(rule) || 'tout le temps') })));
  });
  const marker = h('span', { class: 'schedule-today', 'aria-hidden': 'true' });
  marker.style.left = pct(toUtc(today) + DAY_MS / 2) + '%';
  return h('section', { class: 'card schedule', id: 'rules-schedule', 'aria-labelledby': 'schedule-title' },
    h('h2', { id: 'schedule-title', class: 'sr-only', text: 'Dans le temps' }),
    h('div', { class: 'schedule-grid' },
      h('div', { class: 'schedule-head' }, h('span', { class: 'schedule-label' }), h('span', { class: 'schedule-track schedule-months' }, months)),
      h('ol', { class: 'schedule-rows' }, rows),
      h('div', { class: 'schedule-overlay', 'aria-hidden': 'true' }, h('span', { class: 'schedule-label' }), h('span', { class: 'schedule-track' }, marker))),
    h('p', { class: 'small-text muted schedule-legend', text: 'Le trait vertical : aujourd\'hui (' + dayText(today) + ').' }));
}

// Message après enregistrement : où retrouver le travail, et l'envoi aux PC proposé (jamais déclenché tout seul).
function recentNotice(id) {
  const rule = id && state.rules.find((r) => r.id === id);
  if (!rule) return null;
  const sentence = ruleSentence(rule, { tag: 'span', className: 'done-sentence' });
  if (rule.draft) {
    return h('div', { class: 'done-box info-box', id: 'rules-done', role: 'status' },
      h('p', {}, h('strong', { text: 'Brouillon enregistré. ' }), sentence),
      h('p', { text: 'Il est gardé pour plus tard dans la rubrique « Brouillons » ci-dessous, et dans l\'accueil (rubrique « En cours »). Rien n\'est envoyé aux PC.' }),
      h('div', { class: 'row' }, h('a', { class: 'btn-link', href: editHref(rule), text: 'Reprendre le brouillon' })));
  }
  return h('div', { class: 'done-box ok-box', id: 'rules-done', role: 'status' },
    h('p', {}, h('strong', { text: 'Enregistrée, prête à envoyer. ' }), sentence),
    h('p', { text: 'Elle partira au prochain envoi aux PC. Rien n\'est encore envoyé : envoyez-la quand vous êtes prêt, puis suivez l\'envoi dans « Envois aux PC ».' }),
    h('div', { class: 'row' },
      h('button', { type: 'button', id: 'rules-done-send', onclick: () => publishNow({ highlight: { rules: [rule.id] } }) }, icon('send'), h('span', { text: 'Envoyer aux PC' })),
      isCampaign(rule) ? contextLink({ href: '#/campagne/' + encodeURIComponent(rule.id), text: 'Voir la fiche de la campagne', className: 'btn-link' }) : null));
}

// =====================================================================================================================
// FORMULAIRE « CHOISIR QUI REÇOIT UNE SIGNATURE »
// =====================================================================================================================

async function renderForm(main, params) {
  const today = isoToday();
  const editingId = params.get('regle') || null;
  let original = editingId ? state.rules.find((r) => r.id === editingId) : null;
  const back = h('a', { href: '#/rules', class: 'back-link-inline', text: '← Destinataires et périodes' });
  if (editingId && !original) {
    main.replaceChildren(h('div', { class: 'stack dest-screen' }, back, h('h1', { text: 'Introuvable' }),
      h('p', { class: 'muted', text: 'Cette ligne a peut-être été supprimée (par un collègue ?).' }), h('a', { class: 'btn-link', href: '#/rules', text: 'Voir Destinataires et périodes' })));
    return;
  }
  if (original && isAddition(original)) {
    main.replaceChildren(h('div', { class: 'stack dest-screen' }, back, h('h1', { text: ruleLabel(original) }),
      ruleSentence(original),
      h('p', { class: 'info-box', text: 'C\'est une bannière ajoutée sous la signature : elle se modifie dans l\'assistant « Ajouter une bannière ».' }),
      h('div', { class: 'row' }, h('a', { class: 'btn-link primary', href: editHref(original), text: 'Modifier la bannière' }), h('a', { class: 'btn-link', href: '#/campagne/' + encodeURIComponent(original.id), text: 'Voir sa fiche' }))));
    return;
  }
  const me = await currentUserId();
  const banners = bannerTemplateIds();
  const copyOf = !original && params.get('copie') ? state.rules.find((r) => r.id === params.get('copie') && !isAddition(r)) : null;
  const presetTemplate = params.get('modele');
  const presetIsBanner = presetTemplate && banners.has(presetTemplate);
  const others = () => liveSignatureRules().filter((r) => !original || r.id !== original.id);
  const defaultPosition = () => {
    const list = others();
    for (let i = list.length - 1; i >= 0; i--) if (targetsOf(list[i]).some((t) => t.kind === 'All') && list[i].enabled !== false && !list[i].validFrom && !list[i].validUntil) return i;
    return list.length;
  };
  const positionOf = (rule) => { const list = others(); const i = list.findIndex((x) => byPriority(rule, x) < 0); return i < 0 ? list.length : i; };

  let draft = original ? clone(original)
    : copyOf ? { ...clone(copyOf), id: '', name: 'Copie de ' + ruleLabel(copyOf), draft: false, enabled: true }
      : {
        id: '', name: '', priority: 0, enabled: true, target: { kind: 'All' }, alsoTargets: null, exclusions: [], action: 'ApplyTemplate',
        templateId: presetTemplate && !presetIsBanner && state.templates.some((t) => t.id === presetTemplate) ? presetTemplate : null, lock: 'Enforced', validFrom: null, validUntil: null,
      };
  let position = original ? positionOf(original) : copyOf ? Math.min(positionOf(copyOf), others().length) : defaultPosition();
  const originalPosition = position;
  let nameTouched = Boolean(original || copyOf);
  let periodValid = true;
  let daysValid = true;
  // Égalité avec un autre groupe (mêmes personnes, chacun sa signature) : retenue pour poser la question tant qu'on la voit.
  let tie = null;
  let tieChoice = null;
  const setTie = (value) => {
    tieChoice = value;
    const ids = tie ? tie.others.map((o) => o.id) : [];
    const kept = (draft.winsOver || []).filter((id) => !ids.includes(id));
    draft.winsOver = value === 'mine' ? [...kept, ...ids] : kept;
    if (!draft.winsOver.length) delete draft.winsOver;
    if (value === null) tie = null;
    if (ready) changed();
  };
  let snapshot = '';
  let ready = false;
  const takeSnapshot = () => JSON.stringify({ draft, position });
  const dirty = () => takeSnapshot() !== snapshot;
  const fullList = () => { const list = others().map((r) => r); list.splice(position, 0, asLive(draft)); return list; };
  const isDraftWork = () => !original || Boolean(original.draft);

  // ---------- éléments ----------
  const errorBox = h('div', { class: 'error-box', role: 'alert', id: 'rule-form-error', hidden: true, tabindex: '-1' });
  const sentenceBox = h('div', { id: 'rule-sentence' });
  const problemsBox = h('div', { id: 'rule-problems' });
  const coverageBox = h('div', { id: 'rule-coverage', 'aria-live': 'polite' });
  const overlapBox = h('div', { id: 'rule-overlap' });
  const changesBox = h('div', { id: 'rule-changes' });
  const previewBox = h('div', { id: 'rule-preview', class: 'rule-preview' });
  const timelineBox = h('div', { id: 'rule-timeline' });
  const saveButton = h('button', { type: 'button', class: 'primary', id: 'rule-save' }, icon('check'), h('span', { text: original && !original.draft ? 'Enregistrer les modifications' : 'Enregistrer' }));
  const draftButton = h('button', { type: 'button', id: 'rule-save-draft' }, icon('draft'), h('span', { text: 'Enregistrer pour plus tard' }));
  const fieldErrors = {};
  const fieldError = (key) => (fieldErrors[key] = h('p', { class: 'field-error', id: 'err-' + key, role: 'alert', hidden: true }));

  // ---------- étape 1 : quelle signature ? ----------
  const sigFilter = state.templates.length > 8 ? h('input', { type: 'search', placeholder: 'Rechercher une signature…', 'aria-label': 'Rechercher une signature', class: 'sig-filter' }) : null;
  const sigList = h('div', { class: 'sig-choices', role: 'radiogroup', 'aria-labelledby': 'step-sig-title', id: 'sig-choices' });
  const specialList = h('div', { class: 'sig-choices sig-special', role: 'radiogroup', 'aria-label': 'Autres choix' });
  const currentChoice = () => (draft.action === 'NoSignature' ? 'none' : draft.action === 'KeepPersonal' ? 'personal' : draft.templateId ? 't:' + draft.templateId : '');
  const choice = (value, label, hint) => {
    const id = 'sig-' + value.replace(/[^a-z0-9-]/gi, '_');
    const input = h('input', { type: 'radio', name: 'rule-signature', value, checked: currentChoice() === value, id });
    input.addEventListener('change', () => {
      if (value === 'none') { draft.action = 'NoSignature'; draft.templateId = null; } else if (value === 'personal') { draft.action = 'KeepPersonal'; draft.templateId = null; } else { draft.action = 'ApplyTemplate'; draft.templateId = value.slice(2); }
      changed();
    });
    return h('label', { class: 'sig-choice' + (currentChoice() === value ? ' checked' : '') + (value.startsWith('t:') ? '' : ' sig-choice-special'), for: id }, input,
      h('span', { class: 'choice-text' }, h('strong', { text: label }), hint ? h('span', { class: 'muted small-text', text: hint }) : null));
  };
  function drawSignatures() {
    const fold = (t) => String(t || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
    const f = sigFilter ? fold(sigFilter.value) : '';
    const templates = [...state.templates].filter((t) => !banners.has(t.id) || draft.templateId === t.id)
      .sort((a, b) => String(a.name).localeCompare(String(b.name), 'fr')).filter((t) => !f || fold(t.name).includes(f));
    sigList.replaceChildren(...templates.map((t) => choice('t:' + t.id, t.name)));
    if (!templates.length) sigList.replaceChildren(h('p', { class: 'muted small-text', text: f ? 'Aucune signature ne correspond.' : 'Aucune signature de l\'organisation : créez-en une dans « Signatures et bannières ».' }));
    specialList.replaceChildren(
      choice('personal', 'Chacun garde sa propre signature', 'Celle écrite dans Outlook ; les bannières s\'ajoutent dessous.'),
      choice('none', 'Aucune signature', 'Comptes techniques, envois automatiques : rien, pas même une bannière.'));
  }
  if (sigFilter) sigFilter.addEventListener('input', drawSignatures);
  const templateLink = h('p', { class: 'small-text', id: 'template-link' });
  const drawTemplateLink = () => templateLink.replaceChildren(draft.action === 'ApplyTemplate' && draft.templateId
    ? contextLink({ href: '#/templates/' + encodeURIComponent(draft.templateId), text: 'Voir ou modifier la signature « ' + templateName(draft.templateId) + ' »' }) : '');

  // ---------- étape 2 : pour qui (et sauf qui) ----------
  const audienceBox = h('div', { id: 'audience-box' });
  let audience = null;
  function mountAudience({ startWithGroups = false } = {}) {
    audience = audiencePicker({
      value: { target: draft.target, alsoTargets: draft.alsoTargets, exclusions: draft.exclusions },
      idPrefix: 'target',
      onChange: (v) => { draft.target = v.target; draft.alsoTargets = v.alsoTargets; draft.exclusions = v.exclusions; if (tieChoice) setTie(null); if (ready) changed(); },
    });
    audienceBox.replaceChildren(audience);
    // Nouvelle ligne : on part sur « Un ou plusieurs groupes », le cas le plus fréquent (rien n'est encore choisi).
    if (startWithGroups) { const radio = audience.querySelector('#target-groups'); if (radio) { radio.checked = true; radio.dispatchEvent(new Event('change')); } }
  }
  // Adresse précise absente de Personnes et services (alias, boîte partagée) : ajoutée aux destinataires ou aux exceptions.
  const addressInput = h('input', { type: 'email', id: 'target-address-input', placeholder: 'adresse@exemple.fr', autocomplete: 'off' });
  const addressError = h('p', { class: 'field-error', role: 'alert', hidden: true });
  const addAddress = (asException) => {
    const value = addressInput.value.trim().toLowerCase();
    if (!/^[^@\s<>"]+@[^@\s<>"]+\.[^@\s<>"]+$/.test(value)) { addressError.textContent = 'Adresse e-mail incomplète.'; addressError.hidden = false; addressInput.focus(); return; }
    addressError.hidden = true;
    const v = audience.getValue();
    if (asException) {
      draft.exclusions = [...(v.exclusions || []), { kind: 'User', value }];
    } else {
      const list = targetsOf(v).filter((t) => t.kind !== 'All' && t.value);
      list.push({ kind: 'User', value });
      draft.target = list[0]; draft.alsoTargets = list.length > 1 ? list.slice(1) : null; draft.exclusions = v.exclusions || [];
    }
    addressInput.value = '';
    mountAudience();
    changed();
    addressInput.focus();
  };
  const addressFold = h('details', { class: 'fold address-fold', id: 'target-address' },
    h('summary', { text: 'Une adresse qui n\'est pas dans Personnes et services ?' }),
    h('div', { class: 'stack' },
      h('label', { for: 'target-address-input', class: 'small-text', text: 'Adresse précise (alias, boîte partagée…)' }),
      h('div', { class: 'row' }, addressInput,
        h('button', { type: 'button', class: 'small', id: 'target-address-add', text: 'L\'ajouter aux destinataires', onclick: () => addAddress(false) }),
        h('button', { type: 'button', class: 'small', id: 'target-address-except', text: 'L\'ajouter aux exceptions', onclick: () => addAddress(true) })),
      addressError));

  // ---------- étape 3 : quand ? ----------
  const checkButton = h('button', { type: 'button', id: 'check-dates', class: 'small', text: 'Voir avant, pendant et après', title: 'Ce que reçoivent les personnes concernées la veille du début, le premier jour et le lendemain de la fin', onclick: () => runTimeline() });
  const period = periodPicker({
    validFrom: draft.validFrom, validUntil: draft.validUntil, idPrefix: 'rule',
    onChange: (v) => { draft.validFrom = v.validFrom; draft.validUntil = v.validUntil; periodValid = v.valid; if (ready) changed(); },
  });
  const messages = messagesPicker({
    value: draft.messages, idPrefix: 'rule',
    onChange: (v) => { if (v) draft.messages = v; else delete draft.messages; if (ready) changed(); },
  });
  const weekdays = weekdaysPicker({
    days: draft.days, idPrefix: 'rule',
    onChange: (v) => { draft.days = v.days; daysValid = v.valid; if (ready) changed(); },
  });

  async function runTimeline() {
    const problems = validate(false);
    if (problems.length) { showProblems(problems, true); return; }
    const dates = checkDates(draft.validFrom, draft.validUntil, today);
    timelineBox.replaceChildren(h('p', { class: 'muted', text: 'Vérification en cours…' }));
    const t = await timelineFor(fullList(), position, dates.map((d) => d.date));
    timelineBox.replaceChildren(h('h3', { class: 'small-title', tabindex: '-1', id: 'timeline-title', text: 'Ce que reçoivent les personnes concernées avant, pendant et après' }), timelineView(t, dates));
    const title = timelineBox.querySelector('#timeline-title');
    if (title) title.focus();
  }

  // ---------- étape 4 : nom ; plus d'options (place dans la liste, modifiable par la personne) ----------
  const nameInput = h('input', { type: 'text', id: 'rule-name', maxlength: '200', value: draft.name || '' });
  nameInput.addEventListener('input', () => { nameTouched = true; draft.name = nameInput.value; changed(); });
  const lockBox = h('div', { class: 'stack', role: 'radiogroup', 'aria-labelledby': 'lock-title', id: 'lock-box' });
  function drawLock() {
    lockBox.replaceChildren(h('p', { class: 'small-title', id: 'lock-title', text: 'Modifiable par la personne ?' }),
      ...[['Enforced', 'Non (recommandé)', 'La personne ne peut ni la modifier ni en choisir une autre.'], ['FillOnly', 'Oui', 'La signature est proposée dans Outlook ; la personne peut la changer.']].map(([value, label, hint]) => {
        const input = h('input', { type: 'radio', name: 'rule-lock', value, id: 'lock-' + value, checked: (draft.lock || 'Enforced') === value });
        input.addEventListener('change', () => { draft.lock = value; changed(); });
        return h('label', { class: 'sig-choice', for: input.id }, input, h('span', { class: 'choice-text' }, h('strong', { text: label }), h('span', { class: 'muted small-text', text: hint })));
      }));
  }
  const advancedSummary = h('span', { class: 'advanced-values' });
  const drawAdvancedSummary = () => {
    advancedSummary.textContent = draft.action === 'ApplyTemplate' ? ' — modifiable par la personne : ' + ((draft.lock || 'Enforced') === 'Enforced' ? 'non' : 'oui') : '';
  };

  // ---------- validation ----------
  // full : tout ce qu'il faut pour « Enregistrer » ; sinon (brouillon) seules les dates incohérentes bloquent.
  function validate(full = true) {
    const problems = [];
    if (full && draft.action === 'ApplyTemplate' && !draft.templateId) problems.push({ key: 'signature', step: 'step-sig', message: 'Choisissez la signature (étape 1).' });
    const targets = targetsOf(draft);
    if (full && !targets.some((t) => t.kind === 'All') && !targets.some((t) => t.value)) problems.push({ key: 'target', step: 'step-who', message: 'Choisissez au moins un groupe ou une personne (étape 2).' });
    if (!daysValid) problems.push({ key: 'period', step: 'step-when', message: 'Cochez au moins un jour de la semaine (étape 3).' });
    if (!periodValid) problems.push({ key: 'period', step: 'step-when', message: draft.validFrom && draft.validUntil && draft.validUntil < draft.validFrom ? 'Le dernier jour doit être après le premier jour (étape 3).' : 'Indiquez le premier ou le dernier jour de la période (étape 3).' });
    return problems;
  }

  function showProblems(problems, focus) {
    for (const el of Object.values(fieldErrors)) { el.hidden = true; el.textContent = ''; }
    problemsBox.replaceChildren(problems.length ? h('div', { class: 'warning-box stack' },
      h('p', {}, h('strong', { text: 'À compléter avant d\'enregistrer :' })),
      h('ul', { class: 'problem-list' }, problems.map((p) => h('li', {}, h('button', { type: 'button', class: 'link-button', text: p.message, onclick: () => goToStep(p) }))))) : '');
    for (const p of problems) {
      const el = fieldErrors[p.key];
      if (el && el.isConnected) { el.textContent = p.message; el.hidden = false; }
    }
    if (focus && problems.length) goToStep(problems[0]);
  }

  function goToStep(p) {
    const section = document.getElementById(p.step);
    if (!section) return;
    section.scrollIntoView({ block: 'start' });
    const target = section.querySelector('input:not([type=hidden]):not([disabled]), select, button');
    (target || section).focus({ preventScroll: true });
  }

  // ---------- vérification (calculée sur la saisie) ----------
  // Jour où la vérification est calculée : aujourd'hui, ou le premier jour concerné (début des dates, jour de la semaine).
  function referenceDate() {
    const wanted = new Set(ruleDays(draft).map((d) => d.key));
    const names = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
    const weekday = (iso) => names[new Date(iso + 'T12:00:00Z').getUTCDay()];
    if (draft.validUntil && draft.validUntil < today) return { date: draft.validUntil, label: 'le ' + dayTextAuto(draft.validUntil) + ' (dernier jour, période terminée)' };
    let date = draft.validFrom && draft.validFrom > today ? draft.validFrom : today;
    const start = date;
    if (wanted.size) {
      for (let i = 0; i < 7 && !wanted.has(weekday(date)); i++) date = addDays(date, 1);
      if (date === today) return { date, label: 'aujourd\'hui (' + daysText(draft.days) + ')' };
      return { date, label: 'le ' + longDayText(date).replace(/ \d{4}$/, '') + ' (premier jour concerné)' };
    }
    if (start !== today) return { date: start, label: 'le ' + dayTextAuto(start) + ' (premier jour)' };
    return { date: today, label: 'dès l\'envoi aux PC' };
  }

  const templateCache = new Map();
  async function drawPreview(personId, personLabel) {
    if (draft.action === 'NoSignature') { previewBox.replaceChildren(h('p', { class: 'muted small-text', text: 'Aucune signature : rien n\'est ajouté, pas même une bannière.' })); return; }
    const caption = (text) => h('p', { class: 'preview-legend small-text muted' }, icon('info'), h('span', { text }));
    if (draft.action === 'KeepPersonal') {
      previewBox.replaceChildren(h('h3', { class: 'small-title', text: 'Aperçu' }), previewFrame(personalExampleHtml({ name: personLabel })), caption('Exemple : la vraie signature de chacun, écrite dans Outlook, est gardée telle quelle.'));
      return;
    }
    if (!draft.templateId) { previewBox.replaceChildren(); return; }
    const id = draft.templateId;
    if (!templateCache.has(id)) { const t = await api('GET', '/api/templates/' + encodeURIComponent(id)); templateCache.set(id, t.ok ? t.data : null); }
    const template = templateCache.get(id);
    if (!template || draft.templateId !== id) return;
    const r = await api('POST', '/api/preview', { template, personId });
    if (draft.templateId !== id) return;
    previewBox.replaceChildren(h('h3', { class: 'small-title', text: 'Aperçu' + (personLabel ? ' pour ' + personLabel : '') }),
      r.ok && r.data && r.data.ok ? previewFrame(r.data.html) : h('p', { class: 'muted small-text', text: 'Aperçu indisponible : cette signature contient une erreur.' }));
  }

  let verifyToken = 0;
  const verify = debounce(async () => {
    const token = ++verifyToken;
    const blocking = validate(true);
    if (blocking.length) {
      coverageBox.replaceChildren(h('p', { class: 'muted', text: 'Complétez les étapes pour voir qui recevra cette signature.' }));
      overlapBox.replaceChildren();
      changesBox.replaceChildren();
      drawPreview(null, null);
      return;
    }
    coverageBox.replaceChildren(h('p', { class: 'muted', text: 'Calcul en cours…' }));
    const ref = referenceDate();
    const list = fullList();
    const showChanges = true;
    const before = liveSignatureRules();
    const [c, diff] = await Promise.all([coverageFor(list, position, ref.date), showChanges ? compareRules(before, list) : null]);
    if (token !== verifyToken) return;
    if (!c.error && c.tiedCount && !tieChoice) {
      const rules = list.filter((r) => !isAddition(r));
      const others = new Map();
      for (const t of c.tied || []) { const other = rules[t.otherIndex]; if (other && other.id) others.set(other.id, { id: other.id, name: t.other, signature: t.otherSignature }); }
      tie = others.size ? { count: c.tiedCount, personIds: new Set((c.tied || []).map((t) => t.person.id)), others: [...others.values()] } : null;
    } else if (!c.error && !c.tiedCount && !tieChoice) {
      tie = null;
    }
    overlapBox.replaceChildren(overlapView(c, diff, draft, { signature: templateName(draft.templateId), editing: Boolean(original && !original.draft), tie, tieChoice, onTie: setTie }));
    const forMessages = draft.messages === 'Internal' ? ', pour leurs messages internes' : draft.messages === 'External' ? ', pour leurs messages vers l\'extérieur' : '';
    coverageBox.replaceChildren(gapView(c, draft, { dateLabel: ref.label + forMessages, signature: templateName(draft.templateId), savedId: original && !original.draft && !dirty() ? original.id : null, date: ref.date }));
    changesBox.replaceChildren(showChanges ? changesView(diff, {
      fold: true,
      lead: original && !original.draft ? 'Avec ces modifications : ' : 'Une fois envoyée aux PC : ',
      empty: original && !original.draft ? 'Avec ces modifications, personne ne change de signature.' : 'Personne ne change de signature (une signature plus précise les concerne déjà toutes ?).',
    }) : '');
    const first = !c.error && c.applied && c.applied[0];
    drawPreview(first ? first.id : null, first ? first.name : null);
  }, 350);

  function changed() {
    if (!nameTouched) { draft.name = autoName(draft); nameInput.value = draft.name; }
    sentenceBox.replaceChildren(ruleSentence(draft, { className: 'assign-sentence rule-sentence big' }));
    drawTemplateLink();
    drawAdvancedSummary();
    lockBox.hidden = draft.action !== 'ApplyTemplate';
    main.querySelectorAll('.sig-choice').forEach((label) => { const input = label.querySelector('input'); if (input) label.classList.toggle('checked', input.checked); });
    if (problemsBox.childElementCount) showProblems(validate(true), false);
    if (dirty()) document.body.dataset.unsaved = '1'; else delete document.body.dataset.unsaved;
    timelineBox.replaceChildren();
    checkButton.hidden = (!draft.validFrom && !draft.validUntil) || ruleDays(draft).length > 0;
    verify();
  }

  // ---------- enregistrement : une ligne à la fois ----------
  // Priorité envoyée : celle de la place choisie (la console décale les suivantes) ; inchangée si la place n'a pas changé.
  function priorityFor() {
    if (original && position === originalPosition && original.priority > 0) return original.priority;
    const list = others();
    const prev = position > 0 ? list[position - 1].priority : 0;
    const next = position < list.length ? list[position].priority : null;
    if (next === null) return prev + 10;
    if (next - prev >= 2) return prev + Math.floor((next - prev) / 2);
    return next;
  }

  // Un collègue a-t-il modifié ou supprimé cette ligne depuis l'ouverture du formulaire ?
  async function colleagueCheck() {
    if (!original) return { ok: true };
    const r = await api('GET', '/api/rules');
    if (!r.ok || !r.data) return { ok: true };
    const now = (r.data.rules || []).find((x) => x.id === original.id);
    if (!now) {
      original = null;
      return { ok: false, message: 'Cette ligne a été supprimée entre-temps (par un collègue ?). Votre saisie est conservée : enregistrez de nouveau pour la recréer.' };
    }
    const same = (a) => JSON.stringify({ ...a, priority: 0, name: String(a.name || '').trim() });
    if (same(now) === same(original)) return { ok: true };
    const by = stampText((r.data.stamps || {})[original.id], { currentUserId: me, verb: 'modifiée' });
    const choice = await choiceDialog({
      title: 'Un collègue a modifié cette ligne entre-temps',
      message: ['« ' + ruleLabel(now) + ' » a été ' + (by || 'modifiée') + ' depuis que vous l\'avez ouverte.', 'Enregistrer votre version remplacera la sienne. Vous pouvez aussi rouvrir la ligne pour voir sa version (votre saisie sera perdue).'],
      choices: [{ value: 'reload', label: 'Voir sa version' }, { value: 'mine', label: 'Enregistrer ma version', kind: 'primary' }],
    });
    if (choice === 'mine') return { ok: true };
    if (choice === 'reload') { snapshot = takeSnapshot(); delete document.body.dataset.unsaved; await loadAll(); await renderForm(main, params); return { ok: false, silent: true }; }
    return { ok: false, silent: true };
  }

  async function save({ asDraft }) {
    errorBox.hidden = true;
    const problems = validate(!asDraft);
    if (problems.length) {
      showProblems(problems, true);
      return { ok: false, message: 'Saisie incomplète : ' + problems.map((p) => p.message).join(' ') };
    }
    const check = await colleagueCheck();
    if (!check.ok) {
      if (check.message) { errorBox.replaceChildren(h('p', { text: check.message })); errorBox.hidden = false; errorBox.focus(); }
      return { ok: false, message: check.message || 'Enregistrement annulé.' };
    }
    const rule = { ...clone(draft), draft: Boolean(asDraft), priority: priorityFor(), name: String(draft.name || '').trim() || autoName(draft) };
    if (rule.action !== 'ApplyTemplate') rule.templateId = null;
    if (!rule.alsoTargets || !rule.alsoTargets.length) delete rule.alsoTargets;
    saveButton.disabled = true; draftButton.disabled = true;
    const id = original ? original.id : 'nouvelle';
    const r = await api('PUT', '/api/rules/' + encodeURIComponent(id), rule);
    saveButton.disabled = false; draftButton.disabled = false;
    if (!r.ok || !r.data || !r.data.rule) {
      const message = (r.data && r.data.message) || 'la console n\'a pas pu enregistrer (erreur ' + r.status + ')';
      errorBox.replaceChildren(h('p', {}, h('strong', { text: 'Non enregistré : ' }), message + '. Votre saisie est conservée : vérifiez-la, puis cliquez de nouveau sur « ' + (asDraft ? 'Enregistrer pour plus tard' : 'Enregistrer') + ' ».'));
      errorBox.hidden = false;
      errorBox.focus();
      return { ok: false, message: 'Non enregistré : ' + message + '. Votre saisie est conservée.' };
    }
    const saved = r.data.rule;
    // « Elles gardent l'autre signature » : l'autre passe avant celle-ci pour ces personnes (choix noté comme « À décider »).
    if (tieChoice === 'theirs' && tie) {
      for (const other of tie.others) await ruleAction({ id: other.id }, 'prioriser', { over: saved.id });
    }
    snapshot = takeSnapshot();
    delete document.body.dataset.unsaved;
    original = saved;
    await refreshStatus();
    return { ok: true, id: saved.id, draft: saved.draft };
  }

  // Quitter avec une saisie non enregistrée : « Enregistrer et continuer » la garde en brouillon (rien n'est envoyé),
  // sauf une ligne déjà prête ou envoyée, qui reste prête.
  setLeaveGuard(() => (dirty()
    ? '« ' + (String(draft.name || '').trim() || 'Nouvelle ligne') + ' » n\'est pas enregistrée.' + (isDraftWork() ? ' « Enregistrer et continuer » la garde comme brouillon : rien n\'est envoyé aux PC.' : '')
    : null), { save: () => save({ asDraft: isDraftWork() }) });

  saveButton.addEventListener('click', async () => {
    const r = await save({ asDraft: false });
    if (r.ok) location.hash = '#/rules?enregistree=' + encodeURIComponent(r.id);
  });
  draftButton.addEventListener('click', async () => {
    const r = await save({ asDraft: true });
    if (r.ok) location.hash = '#/rules?enregistree=' + encodeURIComponent(r.id);
  });

  async function removeFromForm() {
    const result = await deleteRule(original);
    if (!result || !result.ok) return;
    snapshot = takeSnapshot();
    delete document.body.dataset.unsaved;
    location.hash = '#/rules';
  }

  // ---------- mise en page : une carte, quatre étapes ; la vérification à droite (dessous sur tablette) ----------
  const step = (id, number, title, ...content) => h('section', { class: 'stack form-step', id, 'aria-labelledby': id + '-title', tabindex: '-1' },
    h('h2', { id: id + '-title' }, h('span', { class: 'step-number', 'aria-hidden': 'true', text: String(number) }), h('span', { text: title })),
    ...content);

  drawSignatures();
  mountAudience({ startWithGroups: !original && !copyOf });
  drawLock();

  const st = original ? ruleState(original, state.ruleStates[original.id], today) : null;
  const stamp = original ? stampText(state.ruleStamps[original.id], { currentUserId: me, verb: original.draft ? 'préparé' : 'modifiée' }) : '';
  const title = original ? (original.draft ? 'Reprendre le brouillon « ' + ruleLabel(original) + ' »' : 'Modifier « ' + ruleLabel(original) + ' »') : 'Donner une signature à des personnes';
  main.replaceChildren(h('div', { class: 'dest-screen stack rule-form' },
    h('div', { class: 'page-head' },
      h('div', { class: 'page-head-text' }, back, h('h1', { text: title }),
        original ? h('p', { class: 'muted small-text form-state' }, stateBadge(st), stamp ? ' ' + stamp.charAt(0).toUpperCase() + stamp.slice(1) + '.' : null) : null,
        helpTip([
          'La vérification (à droite, ou sous le formulaire sur tablette) est calculée sur votre saisie : rien n\'est enregistré avant d\'avoir cliqué sur un bouton « Enregistrer », et rien n\'est envoyé aux PC avant « Envoyer aux PC ».',
          '« Enregistrer pour plus tard » garde un brouillon : il n\'est jamais envoyé, même quand un collègue envoie ses changements. « Enregistrer » la rend prête : elle partira au prochain envoi aux PC.',
          'Dates : le premier et le dernier jour sont inclus. Le lendemain du dernier jour, chacun retrouve sa signature habituelle tout seul.',
          'Exceptions : une personne exclue n\'est pas concernée ; elle reçoit la signature qu\'elle aurait sans ce choix.',
          'Si une personne est concernée par plusieurs signatures, la plus précise l\'emporte : une personne nommée passe avant son groupe, un groupe avant tout le personnel ; pendant ses dates ou ses jours, une campagne passe avant la signature habituelle. La vérification le dit avant d\'enregistrer.',
          'Jours de la semaine : les autres jours, chacun reçoit sa signature habituelle. La personne peut aussi choisir elle-même, depuis l\'icône près de l\'horloge, « Aujourd\'hui je travaille pour… ».',
        ]))),
    presetIsBanner ? h('p', { class: 'info-box', id: 'rule-banner-note' }, '« ' + templateName(presetTemplate) + ' » est une bannière : elle s\'ajoute sous la signature de chacun. ', h('a', { href: '#/banniere', text: 'Ajouter une bannière' }), '.') : null,
    errorBox,
    h('div', { class: 'rule-form-layout' },
      h('div', { class: 'stack rule-form-main' },
        h('div', { class: 'card rule-form-steps' },
          step('step-sig', 1, 'Quelle signature ?', sigFilter, sigList, specialList, fieldError('signature'), templateLink),
          step('step-who', 2, 'Pour qui ?', audienceBox, fieldError('target'), addressFold),
          step('step-when', 3, 'Quand ?', period,
            h('div', { class: 'stack days-block' }, h('p', { class: 'small-title', text: 'Quels jours ?' }), weekdays,
              h('p', { class: 'field-help', text: 'Pour une personne qui travaille certains jours dans un autre service : choisissez les jours où elle reçoit cette signature.' })),
            h('div', { class: 'stack days-block' }, h('p', { class: 'small-title', text: 'Pour quels messages ?' }), messages),
            fieldError('period'), h('div', { class: 'row' }, checkButton), timelineBox),
          step('step-name', 4, 'Nom',
            h('div', { class: 'field' }, h('label', { for: 'rule-name', class: 'sr-only', text: 'Nom (pour vous y retrouver)' }), nameInput,
              h('p', { class: 'field-help', text: 'Pour vous y retrouver ; proposé automatiquement.' })),
            h('details', { class: 'advanced' }, h('summary', {}, h('span', { text: 'Plus d\'options' }), advancedSummary),
              h('div', { class: 'stack advanced-body' },
                lockBox)))),
        h('div', { class: 'form-actions-block' },
          h('div', { class: 'row form-actions' },
            original ? h('button', { type: 'button', class: 'ghost form-delete', id: 'rule-delete', text: original.draft ? 'Supprimer le brouillon' : 'Supprimer', onclick: removeFromForm }) : null,
            h('a', { class: 'btn-link', href: '#/rules', text: 'Annuler' }),
            isDraftWork() ? draftButton : null,
            saveButton),
          h('p', { class: 'small-text muted save-hint', id: 'save-hint', text: isDraftWork()
            ? '« Enregistrer pour plus tard » : brouillon, rien n\'est envoyé. « Enregistrer » : prête, elle partira au prochain envoi aux PC — que vous déclenchez vous-même.'
            : 'Les modifications partiront au prochain envoi aux PC — que vous déclenchez vous-même.' }))),
      h('aside', { class: 'card stack rule-check', 'aria-labelledby': 'check-title' },
        h('h2', { id: 'check-title', text: 'Vérification' }),
        sentenceBox, problemsBox, overlapBox, coverageBox, changesBox, previewBox))));
  ready = true;
  changed();
  snapshot = takeSnapshot(); // le nom proposé automatiquement ne compte pas comme une modification
  delete document.body.dataset.unsaved;
  // « Changer qui la reçoit » / « Changer les dates » depuis une carte : directement à la bonne étape.
  const stepWanted = params.get('etape');
  const stepSection = stepWanted === 'qui' ? document.getElementById('step-who') : stepWanted === 'quand' ? document.getElementById('step-when') : null;
  if (stepSection) { stepSection.scrollIntoView({ block: 'start' }); stepSection.focus({ preventScroll: true }); return; }
  const focusTarget = presetTemplate && !original ? document.getElementById('target-groups') : main.querySelector('h1');
  if (focusTarget) focusTarget.focus({ preventScroll: true });
}

