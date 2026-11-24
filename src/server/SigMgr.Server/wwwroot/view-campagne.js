// ---------- écran « Fiche d'une campagne » : #/campagne/<id> (chantier R2) ----------
// Une campagne = une bannière ajoutée sous la signature (layer « Addition ») ou une signature avec des dates. La fiche dit,
// en phrases : ce qui est prévu, pour qui (nombre réel), quand (dates en clair), l'état, qui l'a préparée ; ce qu'une
// personne recevra avant, pendant et après (aperçus) ; qui est inclus, exclu, qui reçoit une signature plus précise. Actions :
// Modifier, Modifier les dates / Prolonger, Dupliquer, Arrêter / Reprendre, Supprimer — chacune dit qu'elle partira au
// prochain envoi aux PC ; rien n'est envoyé sans « Envoyer aux PC ».
import {
  state, h, api, icon, isoToday, loadAll, publishNow, session, previewFrame, contextLink, setPlaceLabel,
} from './core.js';
import {
  ruleSentence, ruleState, stateBadge, STATES, stampText, templateName, ruleLabel, plural, audienceText, periodSentence,
  longDayText, addDays, bannerPreview, personalExampleHtml, dayText, removesImages,
} from './ui-commun.js';
import { isAddition, editHref } from './ui-affectations-text.js';
import { asLive, coverageFor, gapView, timelineFor, timelineView, checkDates, foldList } from './ui-affectations-checks.js';
import { liveSignatureRules, stopRule, resumeRule, deleteRule, duplicateRule, editDates, NEXT_SEND } from './ui-affectations-actions.js';

const byPriority = (a, b) => (a.priority - b.priority) || (a.id < b.id ? -1 : a.id > b.id ? 1 : 0);
const capital = (t) => t.charAt(0).toUpperCase() + t.slice(1);
// Message à montrer après une action (la fiche est redessinée).
let notice = null;

export async function renderCampagne(main, detail, params) {
  const p = params || new URLSearchParams();
  const id = detail || '';
  const rule = state.rules.find((r) => r.id === id);
  const back = contextLink({ href: '#/rules', text: '← Destinataires et périodes', className: 'back-link-inline' });
  if (!rule) {
    main.replaceChildren(h('div', { class: 'dest-screen stack' }, back, h('h1', { text: 'Campagne introuvable' }),
      h('p', { class: 'muted', text: 'Elle a peut-être été supprimée (par un collègue ?).' }), h('a', { class: 'btn-link', href: '#/rules', text: 'Voir Destinataires et périodes' })));
    return;
  }
  const today = isoToday();
  const s = await session();
  const me = s && s.user ? s.user.id : null;
  const banner = isAddition(rule);
  const sent = state.ruleStates[rule.id];
  const st = ruleState(rule, sent, today);
  const live = !rule.draft && rule.enabled !== false;
  // Campagne terminée : on montre qui elle concernait (bannière : calculée sans ses dates, avec les personnes d'aujourd'hui).
  const ended = Boolean(rule.validUntil && rule.validUntil < today);
  const tense = ended ? 'past' : live ? 'live' : 'would';
  const bilanRule = { ...rule, draft: false, enabled: true, ...(ended ? { validFrom: null, validUntil: null } : {}) };
  setPlaceLabel('la fiche « ' + ruleLabel(rule) + ' »');

  // Bannière : modèle complet (image retirée ?) et bilan chiffré (qui, sous quelle signature, avec quelles autres).
  let template = null;
  let bilan = null;
  let coverage = null;
  let list = null;
  let index = -1;
  if (banner) {
    const [a, b] = await Promise.all([api('GET', '/api/ajouts/' + encodeURIComponent(id)), api('POST', '/api/ajouts/bilan', { rule: bilanRule })]);
    template = a.ok && a.data ? a.data.template : null;
    bilan = b.ok ? b.data : null;
  } else {
    // Signature avec des dates : calculée comme si elle était prête et en place (brouillon ou arrêtée compris).
    list = liveSignatureRules().filter((r) => r.id !== rule.id);
    index = list.findIndex((x) => byPriority(rule, x) < 0);
    if (index < 0) index = list.length;
    list.splice(index, 0, { ...asLive(rule), enabled: true });
  }
  // Retrait d'images (un ou plusieurs logos, ou toutes les images), avec ou sans nouvelle image dessous.
  const isImage = banner && removesImages(template);
  const removedText = !isImage ? null : template.removeAllImages ? 'Toutes les images retirées'
    : (template.removeImages || []).length > 1 ? template.removeImages.length + ' images retirées' : 'Image retirée';
  const kind = isImage ? 'image' : banner ? 'banniere' : 'signature';
  const reference = rule.validFrom && (rule.validFrom > today || (rule.validUntil && rule.validUntil < today)) ? rule.validFrom
    : rule.validUntil && rule.validUntil < today ? rule.validUntil : today;
  if (!banner) coverage = await coverageFor(list, index, reference);

  const redraw = async () => { await loadAll(); await renderCampagne(main, id, new URLSearchParams(personSelect.value ? { personne: personSelect.value } : {})); };
  const after = async (result, message) => {
    if (!result || !result.ok || result.navigated) return;
    notice = { message, send: !rule.draft };
    await redraw();
  };

  // ---------- en-tête : phrase, état, action principale ----------
  const stamp = stampText(state.ruleStamps[rule.id], { currentUserId: me, verb: rule.draft ? 'préparé' : 'modifiée' });
  const edit = editHref(rule, kind);
  const sendButton = (primary) => h('button', { type: 'button', class: primary ? 'primary' : undefined, id: 'campagne-send', onclick: () => publishNow(rule.draft ? { ready: [rule.id], highlight: { rules: [rule.id] } } : { highlight: { rules: [rule.id] } }) }, icon('send'), h('span', { text: 'Envoyer aux PC' }));
  const primary = {
    brouillon: () => contextLink({ href: edit, text: 'Reprendre le brouillon', className: 'btn-link primary', attrs: { id: 'campagne-edit' } }),
    prete: () => sendButton(true),
    programmee: () => contextLink({ href: edit, text: 'Modifier', className: 'btn-link primary', attrs: { id: 'campagne-edit' } }),
    active: () => contextLink({ href: edit, text: 'Modifier', className: 'btn-link primary', attrs: { id: 'campagne-edit' } }),
    terminee: () => h('button', { type: 'button', class: 'primary', id: 'campagne-duplicate', onclick: async () => after(await duplicateRule(rule)) }, h('span', { text: 'Dupliquer' })),
    arretee: () => h('button', { type: 'button', class: 'primary', id: 'campagne-resume', onclick: async () => after(await resumeRule(rule, { quiet: true }), '« ' + ruleLabel(rule) + ' » est reprise.') }, h('span', { text: 'Reprendre la campagne' })),
  }[st]();

  const stateText = {
    brouillon: 'Brouillon gardé pour plus tard : rien n\'est envoyé aux PC, même quand un collègue envoie ses changements. Reprenez-le pour le terminer, ou envoyez-le quand il est prêt.',
    prete: 'Prête à envoyer : elle partira au prochain envoi aux PC. Rien n\'est encore envoyé.',
    programmee: 'Envoyée aux PC : elle commencera le ' + (rule.validFrom ? longDayText(rule.validFrom) : '') + '.',
    active: 'En place' + (rule.validUntil ? ' jusqu\'au ' + longDayText(rule.validUntil) + ' inclus, puis retirée automatiquement.' : ', sans date de fin : jusqu\'à ce que vous l\'arrêtiez.'),
    terminee: 'Terminée : son dernier jour était le ' + (rule.validUntil ? longDayText(rule.validUntil) : '') + '. Chacun a retrouvé sa signature habituelle.',
    arretee: 'Arrêtée : elle n\'est plus appliquée. Rien n\'est supprimé : « Reprendre la campagne » la remet en place.',
  }[st];

  const noticeBox = notice ? h('div', { class: 'done-box ok-box', id: 'campagne-notice', role: 'status' },
    h('p', { text: notice.message }),
    notice.send ? h('p', { class: 'small-text', text: NEXT_SEND }) : null,
    notice.send && st !== 'prete' ? h('div', { class: 'row' }, sendButton(false)) : null) : null;
  notice = null;
  const copyBox = p.get('copie') === '1' ? h('p', { class: 'info-box', id: 'campagne-copy', text: 'Copie enregistrée comme brouillon : modifiez-la (dates, destinataires, image) puis enregistrez-la. Rien n\'est envoyé aux PC. Elle est aussi dans « Brouillons ».' }) : null;

  // ---------- actions ----------
  const actions = h('div', { class: 'row campagne-actions', id: 'campagne-actions' },
    st !== 'brouillon' && st !== 'programmee' && st !== 'active' ? contextLink({ href: edit, text: 'Modifier', className: 'btn-link', attrs: { id: 'campagne-modify' } }) : null,
    h('button', { type: 'button', id: 'campagne-dates', onclick: async () => { const r = await editDates(rule, { quiet: true }); after(r, r && r.message); } }, icon('calendar'), h('span', { text: rule.validUntil && st !== 'brouillon' ? 'Modifier les dates / Prolonger' : 'Modifier les dates' })),
    st !== 'terminee' ? h('button', { type: 'button', id: 'campagne-duplicate', onclick: async () => after(await duplicateRule(rule)) }, h('span', { text: 'Dupliquer' })) : null,
    rule.draft ? sendButton(false) : null,
    !rule.draft && rule.enabled !== false ? h('button', { type: 'button', id: 'campagne-stop', onclick: async () => after(await stopRule(rule, { quiet: true }), '« ' + ruleLabel(rule) + ' » est arrêtée : elle ne sera plus appliquée. Rien n\'est supprimé.') }, h('span', { text: 'Arrêter' })) : null,
    !rule.draft && rule.enabled === false && st !== 'arretee' ? h('button', { type: 'button', id: 'campagne-resume', onclick: async () => after(await resumeRule(rule, { quiet: true }), '« ' + ruleLabel(rule) + ' » est reprise.') }, h('span', { text: 'Reprendre' })) : null,
    h('button', { type: 'button', class: 'ghost form-delete', id: 'campagne-delete', onclick: async () => { const r = await deleteRule(rule); if (r && r.ok) location.hash = '#/rules'; } }, h('span', { text: rule.draft ? 'Supprimer le brouillon' : 'Supprimer' })));

  // ---------- résumé ----------
  const count = banner ? (bilan ? bilan.audience : null) : (coverage && !coverage.error ? coverage.appliedCount : null);
  const refDate = banner ? (bilan && bilan.reference) || today : reference;
  const countText = count === null ? 'calcul impossible pour l\'instant'
    : ({ past: 'concernait ', would: 'concernerait ', live: '' })[tense] + plural(count, 'personne', 'personnes') + (refDate !== today ? (refDate === rule.validFrom ? ' le premier jour' : ' le dernier jour') : '');
  const resultLink = live && !ended && count ? contextLink({ href: '#/result/rule:' + encodeURIComponent(rule.id) + (reference !== today ? '?date=' + reference : ''), text: 'Voir ces personnes', className: 'small-text' }) : null;
  const row = (label, ...value) => [h('dt', { text: label }), h('dd', {}, ...value)];
  const bases = bilan && bilan.bases && bilan.bases.length ? bilan.bases.map((b) => plural(b.count, 'personne', 'personnes') + ' sous ' + (b.kind === 'organisation' ? 'la signature « ' + b.name + ' »' : 'leur propre signature')).join(', ') : null;
  const summary = h('section', { class: 'card stack', id: 'campagne-summary', 'aria-labelledby': 'campagne-summary-title' },
    h('h2', { id: 'campagne-summary-title', text: 'En résumé' }),
    h('dl', { class: 'campagne-facts' },
      row(banner ? (isImage ? removedText + ((template.blocks || []).length ? ', nouvelle image dessous' : '') : 'Bannière ajoutée') : 'Signature', rule.action === 'KeepPersonal' ? 'Chacun garde sa propre signature' : rule.action === 'NoSignature' ? 'Aucune signature'
        : contextLink({ href: '#/templates/' + encodeURIComponent(rule.templateId || ''), text: '« ' + templateName(rule.templateId) + ' »' })),
      row('Pour qui', capital(audienceText(rule))),
      row('Combien', h('strong', { id: 'campagne-count', text: countText }), resultLink ? [' · ', resultLink] : null),
      bases ? row('Sous quelle signature', bases) : null,
      bilan && bilan.stacked ? row('Avec d\'autres bannières', plural(bilan.stacked, 'personne a', 'personnes ont') + ' déjà ' + bilan.stackedWith.map((n) => '« ' + n + ' »').join(', ') + ' : les bannières s\'afficheront l\'une sous l\'autre.') : null,
      row('Quand', capital(periodSentence(rule.validFrom, rule.validUntil)) + '.'),
      row('État', stateBadge(st), ' ', h('span', { class: 'small-text muted', text: STATES[st].hint })),
      stamp ? row(rule.draft ? 'Préparé' : 'Dernière modification', capital(stamp) + '.') : null));

  // ---------- qui est concerné ----------
  const who = h('section', { class: 'card stack', id: 'campagne-who', 'aria-labelledby': 'campagne-who-title' },
    h('h2', { id: 'campagne-who-title', text: 'Qui est concerné' }),
    banner ? bannerWho(bilan, tense) : gapView(coverage, { ...rule, enabled: true }, { dateLabel: reference === today ? 'dès l\'envoi aux PC' : 'le ' + dayText(reference, true), signature: templateName(rule.templateId), savedId: live ? rule.id : null, date: reference }));

  // ---------- avant, pendant, après ----------
  const recipients = banner ? (bilan ? bilan.recipients : []) : (coverage && !coverage.error ? coverage.applied : []);
  const wanted = p.get('personne');
  const firstId = wanted && recipients.some((x) => x.id === wanted) ? wanted : banner && bilan && bilan.example ? bilan.example.personId : recipients[0] && recipients[0].id;
  const personSelect = h('select', { id: 'campagne-person' }, recipients.map((x) => h('option', { value: x.id, text: x.name + (x.email ? ' (' + x.email + ')' : '') })));
  if (firstId) personSelect.value = firstId;
  const abc = h('div', { class: 'abc-grid', id: 'campagne-abc' });
  const dates = periodDates(rule, today);
  const abcSection = h('section', { class: 'card stack', id: 'campagne-timeline', 'aria-labelledby': 'campagne-abc-title' },
    h('h2', { id: 'campagne-abc-title', text: 'Ce qu\'une personne recevra avant, pendant et après' }),
    recipients.length ? h('div', { class: 'field abc-person' }, h('label', { for: 'campagne-person', text: 'Personne' }), personSelect,
      h('p', { class: 'field-help', text: 'Une des ' + plural(count || recipients.length, 'personne concernée', 'personnes concernées') + (recipients.length < (count || 0) ? ' (liste limitée aux ' + recipients.length + ' premières)' : '') + '.' }))
      : h('p', { class: 'muted', text: 'Personne n\'est concerné pour l\'instant.' }),
    abc,
    !banner && dates.some((d) => d.kind === 'before' || d.kind === 'after') ? h('details', { class: 'check-details', id: 'campagne-everyone' },
      h('summary', { text: 'Pour toutes les personnes concernées' }), h('div', { class: 'everyone-box' }, h('p', { class: 'muted small-text', text: 'Ouvrez pour calculer.' }))) : null);
  const everyone = abcSection.querySelector('#campagne-everyone');
  if (everyone) {
    everyone.addEventListener('toggle', async () => {
      if (!everyone.open || everyone.dataset.done) return;
      everyone.dataset.done = '1';
      const box = everyone.querySelector('.everyone-box');
      const check = checkDates(rule.validFrom, rule.validUntil, today);
      const t = await timelineFor(list, index, check.map((d) => d.date));
      box.replaceChildren(timelineView(t, check));
    });
  }

  async function drawAbc() {
    const personId = personSelect.value;
    const person = recipients.find((x) => x.id === personId);
    if (!person) { abc.replaceChildren(); return; }
    const url = new URL(location.href);
    const hash = '#/campagne/' + encodeURIComponent(rule.id) + '?personne=' + encodeURIComponent(personId);
    if (url.hash !== hash) history.replaceState(null, '', hash);
    abc.replaceChildren(...dates.map((d) => h('div', { class: 'abc-col' + (d.kind === 'during' ? ' during' : '') }, h('h3', { text: d.label }), h('p', { class: 'muted small-text', text: d.hint }), h('p', { class: 'muted', text: 'Calcul…' }))));
    const address = person.email || personId;
    const columns = await Promise.all(dates.map((d) => column(d, address, person)));
    if (personSelect.value !== personId) return;
    abc.replaceChildren(...columns);
  }

  // Une colonne : la date, ce que reçoit la personne en clair, puis l'aperçu.
  async function column(d, address, person) {
    const head = [h('h3', { text: d.label }), h('p', { class: 'muted small-text abc-date', text: d.hint })];
    const cls = 'abc-col' + (d.kind === 'during' ? ' during' : '');
    if (!d.date) return h('div', { class: cls + ' empty' }, head, h('p', { class: 'small-text', text: d.empty }));
    const q = '?address=' + encodeURIComponent(address) + '&date=' + d.date;
    const [sig, why] = await Promise.all([api('GET', '/api/signature' + q), api('GET', '/api/rules/explain' + q)]);
    const e = why.ok ? why.data : null;
    const additions = e ? (e.additions || []).filter((a) => a.status === 'Applied') : [];
    let base = !e ? '—' : e.personal ? 'Sa propre signature' : !e.ruleId || !e.templateId ? 'Aucune signature' : '« ' + e.signature + ' »';
    let names = additions.map((a) => a.banner);
    let frame;
    let inEffect = e && (banner ? additions.some((a) => a.ruleId === rule.id) : e.ruleId === rule.id);
    // Pendant, pour une campagne pas encore en place (brouillon ou arrêtée) : aperçu calculé comme si elle l'était.
    if (d.kind === 'during' && !live) {
      if (banner) {
        const b = await api('POST', '/api/ajouts/bilan', { rule: bilanRule, personId: person.id });
        const ex = b.ok && b.data ? b.data.example : null;
        if (ex && ex.personId === person.id) {
          base = ex.baseKind === 'organisation' ? '« ' + ex.baseName + ' »' : 'Sa propre signature';
          names = [...names.filter((n) => n !== templateName(rule.templateId)), templateName(rule.templateId)];
          frame = bannerPreview(ex, { personName: person.name, legend: false });
          inEffect = true;
        }
      } else if (rule.action === 'ApplyTemplate' && rule.templateId) {
        const t = await api('GET', '/api/templates/' + encodeURIComponent(rule.templateId));
        const r = t.ok ? await api('POST', '/api/preview', { template: t.data, personId: person.id }) : null;
        base = '« ' + templateName(rule.templateId) + ' »';
        frame = r && r.ok && r.data && r.data.ok ? previewFrame(r.data.html) : null;
        inEffect = true;
      } else if (rule.action === 'KeepPersonal') {
        base = 'Sa propre signature'; frame = previewFrame(personalExampleHtml({ name: person.name })); inEffect = true;
      } else if (rule.action === 'NoSignature') {
        base = 'Aucune signature'; names = []; frame = previewFrame(''); inEffect = true;
      }
    }
    if (!frame) {
      const html = sig.ok && sig.data ? sig.data.html : null;
      frame = e && e.personal && !html ? previewFrame(personalExampleHtml({ name: person.name })) : previewFrame(html, { personal: sig.ok && sig.data && sig.data.complement ? person.name : null });
    }
    const text = base + names.map((n) => ' + bannière « ' + n + ' »').join('');
    return h('div', { class: cls + (inEffect && d.kind === 'during' ? ' in-effect' : '') },
      head,
      h('p', { class: 'abc-what' }, h('strong', { text })),
      d.kind === 'during' && !inEffect ? h('p', { class: 'small-text warning-text', text: 'Cette personne n\'est pas concernée à cette date (exception, ou une signature plus précise passe avant pour elle).' }) : null,
      h('div', { class: 'abc-preview' }, frame),
      e && e.personal ? h('p', { class: 'preview-legend small-text muted' }, icon('info'), h('span', { text: 'En pointillés : la signature écrite par la personne dans Outlook, gardée telle quelle.' })) : null);
  }
  personSelect.addEventListener('change', drawAbc);

  main.replaceChildren(h('div', { class: 'dest-screen stack campagne' },
    h('div', { class: 'page-head' },
      h('div', { class: 'page-head-text' }, back,
        h('p', { class: 'campagne-kind small-text muted' }, icon(isImage ? 'image' : banner ? 'banner' : 'calendar'), h('span', { text: banner ? (isImage ? (template.removeAllImages ? 'Toutes les images retirées de la signature' : 'Image retirée de la signature') : 'Bannière ajoutée sous la signature') : rule.validFrom || rule.validUntil ? 'Signature avec des dates' : 'Signature de chacun' })),
        h('h1', {}, h('span', { text: ruleLabel(rule) }), ' ', stateBadge(st)),
        ruleSentence(rule, { className: 'rule-sentence big', id: 'campagne-sentence' })),
      h('div', { class: 'row page-actions' }, primary)),
    noticeBox, copyBox,
    h('div', { class: 'campagne-state ' + (st === 'brouillon' ? 'info-box' : st === 'prete' ? 'warning-box' : 'neutral-box'), id: 'campagne-state' }, icon(st === 'brouillon' ? 'draft' : st === 'prete' ? 'clock' : 'info'), h('p', { text: stateText })),
    actions,
    h('p', { class: 'small-text muted', id: 'campagne-actions-hint', text: rule.draft ? 'Brouillon : ces actions ne touchent pas les PC.' : 'Chaque action partira au prochain envoi aux PC : rien n\'est envoyé tant que vous n\'avez pas cliqué sur « Envoyer aux PC ».' }),
    h('div', { class: 'campagne-layout' }, summary, who),
    abcSection));
  drawAbc();
}

// Les trois moments : la veille du début, un jour pendant (le premier, ou aujourd'hui si elle a commencé), le lendemain de la fin.
function periodDates(rule, today) {
  const from = rule.validFrom;
  const until = rule.validUntil;
  const during = from && (from > today || (until && until < today)) ? from : until && until < today ? until : today;
  return [
    from ? { kind: 'before', label: 'Avant', date: addDays(from, -1), hint: 'la veille, ' + longDayText(addDays(from, -1)) }
      : { kind: 'before', label: 'Avant', date: null, hint: 'pas de date de début', empty: 'Visible dès l\'envoi aux PC : pas de « avant ».' },
    { kind: 'during', label: 'Pendant', date: during, hint: (during === from ? 'le premier jour, ' : during === today ? 'aujourd\'hui, ' : 'le dernier jour, ') + longDayText(during) },
    until ? { kind: 'after', label: 'Après', date: addDays(until, 1), hint: 'le lendemain de la fin, ' + longDayText(addDays(until, 1)) }
      : { kind: 'after', label: 'Après', date: null, hint: 'pas de date de fin', empty: 'Pas de date de fin : jusqu\'à ce que vous l\'arrêtiez.' },
  ];
}

// Bannière : qui la reçoit, qui en est exclu, qui n'a aucune signature (rien n'est ajouté), fiches désactivées.
function bannerWho(b, tense) {
  if (!b) return h('p', { class: 'warning-box', text: 'Calcul impossible pour l\'instant.' });
  const person = (x) => [contextLink({ href: '#/directory?personne=' + encodeURIComponent(x.id), text: x.name, className: 'person-link' }), h('span', { class: 'muted small-text', text: ' ' + x.email })];
  const parts = [h('p', { class: 'check-figure ok', id: 'check-applied' }, h('strong', { text: String(b.audience) }), ' ' + ({ live: ['personne la reçoit', 'personnes la reçoivent'], would: ['personne la recevrait', 'personnes la recevraient'], past: ['personne la recevait', 'personnes la recevaient'] })[tense][b.audience > 1 ? 1 : 0] + (b.reference && b.reference !== isoToday() ? ' le ' + dayText(b.reference, true) + ' (premier jour)' : tense === 'past' ? ' (personnes d\'aujourd\'hui)' : '') + '.')];
  if (b.recipients.length) parts.push(h('details', { class: 'check-details', id: 'check-included' }, h('summary', { text: 'Voir les ' + plural(b.audience, 'personne incluse', 'personnes incluses') }), foldList(b.recipients, person)));
  if (b.excluded) parts.push(h('div', { class: 'check-gap', id: 'check-excluded' }, h('p', {}, h('strong', { text: plural(b.excluded, 'personne exclue', 'personnes exclues') }), ' par une exception :'), foldList(b.excludedPeople, person)));
  if (b.withoutSignature) parts.push(h('div', { class: 'check-gap', id: 'check-without' }, h('p', {}, h('strong', { text: plural(b.withoutSignature, 'personne visée n\'a', 'personnes visées n\'ont') }), ' aucune signature (comptes techniques) : rien ne leur est ajouté.'), foldList(b.withoutSignaturePeople, person)));
  if (b.disabled) parts.push(h('p', { class: 'small-text muted', text: plural(b.disabled, 'fiche désactivée est ignorée', 'fiches désactivées sont ignorées') + '.' }));
  if (b.postes) parts.push(h('p', { class: 'small-text muted', text: plural(b.postes, 'PC équipé connu utilise', 'PC équipés connus utilisent') + ' au moins une de ces adresses (personnes prévues, pas PC confirmés).' }));
  return h('div', { class: 'stack check-coverage' }, parts);
}

