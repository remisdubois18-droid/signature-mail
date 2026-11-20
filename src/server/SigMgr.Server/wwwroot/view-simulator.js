import { state, h, api, debounce, issuesList, showAssets, personName, isoToday } from './core.js';

// ---------- vue : tester la passerelle ----------

const SCENARIOS = [
  { id: 'new', label: 'Nouveau message', help: 'L\'utilisateur écrit sans mettre de signature.' },
  { id: 'modified', label: 'Signature modifiée à la main', help: 'L\'utilisateur a retouché sa signature (titre changé).' },
  { id: 'outlook', label: 'Ancienne signature choisie dans Outlook', help: 'L\'utilisateur a effacé la signature officielle et choisi son ancienne signature dans le menu « Signature » d\'Outlook.' },
  { id: 'handwritten', label: 'Signature tapée à la main', help: 'L\'utilisateur a écrit sa propre signature sous « Cordialement » (autre titre, autre numéro).' },
  { id: 'reply', label: 'Réponse à un client', help: 'Réponse avec l\'historique du message d\'origine.' },
  { id: 'protected', label: 'Message signé numériquement', help: 'Message protégé (S/MIME) : il ne doit jamais être modifié.' },
];
const UNKNOWN_SENDER = 'inconnu@ailleurs.example';

function mailFrame(html, title) {
  html = showAssets(html);
  // Styles en attribut uniquement : la politique de sécurité de la console (héritée par l'aperçu) interdit les blocs <style>.
  const doc = '<meta charset="utf-8"><body style="margin:12px 14px;font-family:Arial,Helvetica,sans-serif;font-size:14px;color:#222;background:#fff">' + html;
  const frame = h('iframe', { class: 'mail-frame', sandbox: 'allow-same-origin', title, srcdoc: doc });
  frame.addEventListener('load', () => {
    const root = frame.contentDocument && frame.contentDocument.documentElement;
    if (root) frame.style.height = Math.max(140, root.scrollHeight + 6) + 'px';
  });
  return frame;
}

function mailView(message, title) {
  if (message && message.html) return mailFrame(message.html, title);
  return h('pre', { class: 'preview-text mail-text', text: (message && message.text) || '—' });
}

export async function renderSimulator(main, preselected) {
  const people = state.directory.filter((p) => p.enabled !== false);
  const sender = h('select', { id: 'sim-sender' },
    people.map((p) => h('option', { value: p.email, text: personName(p) + ' — ' + p.email })),
    h('option', { value: UNKNOWN_SENDER, text: 'Personne inconnue de la console — ' + UNKNOWN_SENDER }));
  if (preselected && [...sender.options].some((o) => o.value === preselected)) sender.value = preselected;
  const format = h('select', { id: 'sim-format' }, h('option', { value: 'html', text: 'Mis en forme (HTML)' }), h('option', { value: 'text', text: 'Texte brut' }));
  const subject = h('input', { type: 'text', id: 'sim-subject', value: 'Votre demande' });
  const sendDate = h('input', { type: 'date', id: 'sim-date', value: state.previewDate || isoToday() });
  const message = h('textarea', { id: 'sim-message', rows: '5' });
  message.value = 'Bonjour Monsieur Durand,\n\nVous trouverez ci-dessous les informations demandées.\n\nBien cordialement,';
  const scenarioList = h('div', { class: 'scenarios', role: 'radiogroup', 'aria-label': 'Situation' },
    SCENARIOS.map((s, i) => h('label', { class: 'scenario' },
      h('input', { type: 'radio', name: 'sim-scenario', value: s.id, checked: i === 0 }),
      h('span', {}, h('strong', { text: s.label }), h('span', { class: 'muted small-text', text: s.help })))));
  const result = h('div', { class: 'stack sim-result', 'aria-live': 'polite' }, h('p', { class: 'muted', text: 'Simulation en cours…' }));

  let sequence = 0;
  const run = async () => {
    const id = ++sequence;
    const body = {
      from: sender.value,
      scenario: (scenarioList.querySelector('input:checked') || {}).value || 'new',
      format: format.value,
      subject: subject.value,
      message: message.value,
      date: sendDate.value || null,
    };
    const res = await api('POST', '/api/gateway/simulate', body);
    if (id !== sequence) return; // une saisie plus récente a déjà relancé la simulation
    if (!res.ok) {
      result.replaceChildren(h('div', { class: 'card' }, h('ul', { class: 'issues' }, h('li', { class: 'error', text: (res.data && res.data.message) || 'Simulation impossible.' }))));
      return;
    }
    if (!res.data.ok) {
      result.replaceChildren(h('div', { class: 'card stack' }, h('h2', { text: 'Corrigez d\'abord ces erreurs' }), issuesList(res.data.issues)));
      return;
    }
    const s = res.data.simulation;
    const rule = s.ruleName ? 'Destinataires : « ' + s.ruleName + ' »' + (s.templateName ? ' — signature « ' + s.templateName + ' »' : '') : 'Adresse inconnue de la console : aucune signature.';
    result.replaceChildren(
      h('div', { class: 'card verdict ' + s.kind },
        h('div', { class: 'row' }, h('span', { class: 'pill ' + s.kind, text: s.verdict }), h('span', { class: 'muted small-text', text: rule })),
        h('p', { class: 'verdict-text', text: s.explanation })),
      h('div', { class: 'grid-2' },
        h('div', { class: 'card stack' }, h('h2', { text: 'Ce que l\'expéditeur envoie' }), mailView(s.before, 'Message envoyé')),
        h('div', { class: 'card stack' }, h('h2', { text: 'Ce que reçoit le destinataire' }), mailView(s.after, 'Message reçu'))),
      h('details', { class: 'card' }, h('summary', { text: 'Ce que la passerelle a modifié' }),
        h('ul', { class: 'change-list' }, s.changes.map((c) => h('li', { text: c })))),
      h('details', { class: 'card' }, h('summary', { text: 'Message reçu, au format brut (pour les techniciens)' }),
        h('pre', { class: 'preview-text raw-message', text: s.after.raw })));
  };
  const runSoon = debounce(run, 500);
  [sender, format, sendDate].forEach((el) => el.addEventListener('change', run));
  scenarioList.addEventListener('change', run);
  [subject, message].forEach((el) => el.addEventListener('input', runSoon));

  main.replaceChildren(
    h('div', { class: 'page-head' }, h('div', {},
      h('h1', { text: 'Tester la passerelle' }),
      h('p', { class: 'muted', text: 'Écrivez un message comme le ferait un utilisateur : la console le fait passer par le moteur réel de la passerelle, avec la configuration actuelle (même pas encore envoyée aux PC), et vous montre ce que recevrait le destinataire. Aucun message n\'est envoyé.' }))),
    h('div', { class: 'card stack' },
      h('div', { class: 'grid-fields' },
        h('div', {}, h('label', { for: 'sim-sender', text: 'Expéditeur' }), sender),
        h('div', {}, h('label', { for: 'sim-format', text: 'Format du message' }), format),
        h('div', {}, h('label', { for: 'sim-subject', text: 'Objet' }), subject),
        h('div', {}, h('label', { for: 'sim-date', text: 'Date d\'envoi' }), sendDate)),
      h('div', {}, h('span', { class: 'field-label', text: 'Situation' }), scenarioList),
      h('div', {}, h('label', { for: 'sim-message', text: 'Texte écrit par l\'utilisateur' }), message),
      h('p', { class: 'muted small-text', text: 'La vraie passerelle ajoute en plus le sceau DKIM et vérifie le code secret de la messagerie : ces deux contrôles dépendent du serveur de messagerie et ne sont pas simulés ici.' })),
    result);
  await run();
}
