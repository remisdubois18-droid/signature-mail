import {
  FIELDS, h, api, toast, refreshStatus, frDate, frDateTime,
  pageHeader, field, button, icon, badge, emptyState,
  settingsSections, registerSettingsSection, setLeaveGuard,
} from './core.js';

// ---------- vue : paramètres ----------
// Les sections sont enregistrées avec registerSettingsSection() (core.js) : le chantier « console partagée »
// remplace l'emplacement « Administrateurs » par sa propre section, sans modifier ce fichier.

const FIELD_LABELS = Object.fromEntries(FIELDS);
// Exemples dans le champ (texte indicatif) ; une seule aide sous un champ : celle qui évite une erreur.
const DEFAULT_PLACEHOLDER = {
  company: 'Exemple SA', website: 'www.exemple.fr', street: '12 rue de la Paix', postalCode: '75002',
  city: 'Paris', country: 'France', office: 'Siège',
};
const DEFAULT_HELP = { telephone: 'Le standard : affiché quand une personne n\'a pas de téléphone' };

// Modèle du formulaire partagé par les sections « Organisation », « Informations par défaut », « Date et heure », « Publication ».
const form = { loaded: null, saved: null, model: null, onChange: () => {} };

const snapshot = (m) => JSON.stringify(m);
const isDirty = () => form.model && form.saved !== snapshot(form.model);

function bindText(input, key, sub) {
  input.addEventListener('input', () => {
    if (sub) form.model[sub][key] = input.value; else form.model[key] = input.value;
    form.onChange();
  });
  return input;
}

registerSettingsSection({
  id: 'organisation', order: 10, title: 'Organisation', icon: 'home',
  description: 'Le nom de votre organisation s\'affiche dans la console (il n\'apparaît pas dans les signatures).',
  render(box) {
    const input = bindText(h('input', { type: 'text', maxlength: 100, value: form.model.organizationName, placeholder: 'Exemple SA', autocomplete: 'organization' }), 'organizationName');
    box.append(field({ label: 'Nom de l\'organisation', control: input }));
  },
});

registerSettingsSection({
  id: 'defaults', order: 20, title: 'Informations par défaut', icon: 'people',
  description: 'Utilisées quand la fiche d\'une personne est incomplète (sa fiche n\'est pas modifiée).',
  render(box) {
    const fields = form.loaded.defaultableFields || [];
    box.append(h('div', { class: 'form-grid' }, fields.map((key) => field({
      label: FIELD_LABELS[key] || key,
      optional: true,
      help: DEFAULT_HELP[key],
      control: bindText(h('input', { type: key === 'telephone' ? 'tel' : 'text', inputmode: key === 'website' ? 'url' : undefined, maxlength: 200, value: form.model.defaults[key] || '', placeholder: DEFAULT_PLACEHOLDER[key], 'data-default': key }), key, 'defaults'),
    }))));
  },
});

// Domaines de l'organisation : un message est « interne » quand tous ses destinataires y ont leur adresse. Ceux des
// personnes de « Personnes et services » sont repris tout seuls ; on peut en ajouter (autre site, ancien domaine…).
const DOMAIN = /^(?=.{1,253}$)([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}$/;
export function parseDomains(text) {
  const list = String(text || '').toLowerCase().split(/[\s,;]+/).map((d) => d.replace(/^@/, '').trim()).filter(Boolean);
  return { domains: [...new Set(list)], invalid: list.filter((d) => !DOMAIN.test(d)) };
}

registerSettingsSection({
  id: 'messages', order: 25, title: 'Messages internes', icon: 'people',
  description: 'Un message est interne quand tous ses destinataires ont une adresse de l\'organisation : il peut recevoir une autre signature (choix « Pour quels messages ? » dans Destinataires et périodes).',
  render(box) {
    const auto = form.loaded.internalDomainsAuto || (form.loaded.settings || {}).internalDomainsAuto || [];
    const input = h('input', { type: 'text', id: 'settings-internal-domains', maxlength: 2000, value: (form.model.internalDomains || []).join(', '), placeholder: 'mairie-annexe.fr, ancien-domaine.fr', autocomplete: 'off', spellcheck: 'false' });
    const error = h('p', { class: 'field-error', id: 'settings-internal-domains-error', role: 'alert', hidden: true });
    input.addEventListener('input', () => {
      const { domains, invalid } = parseDomains(input.value);
      form.model.internalDomains = domains.filter((d) => !invalid.includes(d));
      error.hidden = !invalid.length;
      error.textContent = invalid.length ? 'Domaine' + (invalid.length > 1 ? 's' : '') + ' non reconnu' + (invalid.length > 1 ? 's' : '') + ' : ' + invalid.join(', ') + ' (exemple : mairie-annexe.fr).' : '';
      form.onChange();
    });
    box.append(
      h('p', { class: 'small-text', id: 'settings-internal-auto' }, h('strong', { text: 'Repris de Personnes et services : ' }),
        auto.length ? auto.join(', ') : 'aucun pour l\'instant (importez les personnes).'),
      field({ label: 'Autres domaines de l\'organisation', optional: true, control: input, help: 'Séparés par des virgules. Exemple : un autre site, une ancienne adresse.' }),
      error);
  },
});

registerSettingsSection({
  id: 'time', order: 30, title: 'Date et heure', icon: 'clock',
  description: 'Le fuseau horaire décide du jour où une signature temporaire (salon, congés…) commence et s\'arrête.',
  render(box) {
    const select = h('select', { id: 'settings-timezone' },
      h('option', { value: '', text: 'Celui de cet ordinateur — ' + (form.loaded.computerTimeZone || 'inconnu') }),
      (form.loaded.timeZones || []).map((z) => h('option', { value: z.id, text: z.label })));
    select.value = form.model.timeZone || '';
    select.addEventListener('change', () => { form.model.timeZone = select.value; form.onChange(); });
    box.append(field({ label: 'Fuseau horaire', control: select, help: form.loaded.today ? 'Aujourd\'hui, selon le fuseau enregistré : ' + frDate(form.loaded.today) + '.' : undefined }));
  },
});

registerSettingsSection({
  id: 'publication', order: 40, title: 'Outils', icon: 'test',
  description: 'Outils utiles au service informatique.',
  render(box) {
    box.append(
      h('p', { class: 'small-text', text: 'Avant chaque envoi aux PC, la console affiche le bilan des changements. La pastille en haut de l\'écran indique ce qui est prêt à partir.' }),
      h('p', {}, h('a', { class: 'button-link', href: '#/simulator', text: 'Tester la passerelle de messagerie' })));
  },
});

// Section « Administrateurs » : ajoutée seulement en console partagée (view-login.js) ; rien à montrer en mode poste.

registerSettingsSection({
  id: 'about', order: 90, title: 'À propos', icon: 'info', standalone: true,
  description: 'Informations utiles en cas de demande d\'assistance.',
  render(box) {
    const about = form.loaded.about || {};
    const item = (label, value, mono) => [h('dt', { text: label }), h('dd', { class: mono ? 'mono' : undefined, text: value || '—' })];
    box.append(h('dl', { class: 'about-list' },
      item('Identifiant d\'installation', about.installationId, true),
      item('Clé de signature des envois', about.keyId, true),
      item('Dossier des données', about.workspace, true),
      item('Créée le', about.createdAtUtc ? frDateTime(about.createdAtUtc) : '')));
  },
});

export async function renderSettings(main) {
  const res = await api('GET', '/api/settings');
  if (!res.ok) {
    main.replaceChildren(pageHeader({ title: 'Réglages' }), emptyState({ icon: 'error', title: 'Réglages indisponibles', text: 'La console n\'a pas pu lire les réglages. Rechargez la page.' }));
    return;
  }
  const load = (data) => {
    form.loaded = data;
    const s = data.settings || {};
    form.model = {
      organizationName: s.organizationName || '',
      defaults: { ...(s.defaults || {}) },
      timeZone: s.timeZone || '',
      confirmBeforePublish: s.confirmBeforePublish !== false,
      remindUnpublished: s.remindUnpublished !== false,
      internalDomains: [...(s.internalDomains || [])],
    };
    form.saved = snapshot(form.model);
  };
  load(res.data);

  const saveState = h('span', { class: 'save-state', 'aria-live': 'polite' });
  const saveButton = button({ label: 'Enregistrer', kind: 'primary', icon: 'check', id: 'settings-save', onClick: () => save() });
  const cancelButton = button({ label: 'Annuler les modifications', onClick: () => { load(form.loaded); draw(); } });
  const saveBar = h('div', { class: 'save-bar' }, saveState, h('div', { class: 'row' }, cancelButton, saveButton));
  const errorBox = h('div', { class: 'warning-box', role: 'alert', hidden: true });

  const refreshSaveBar = () => {
    const dirty = isDirty();
    saveBar.classList.toggle('dirty', Boolean(dirty));
    saveState.replaceChildren(dirty ? badge('Modifications non enregistrées', 'warning') : h('span', { class: 'muted small-text', text: 'Tout est enregistré.' }));
    saveButton.disabled = !dirty;
    cancelButton.hidden = !dirty;
    if (dirty) document.body.dataset.unsaved = '1'; else delete document.body.dataset.unsaved;
  };
  form.onChange = refreshSaveBar;
  setLeaveGuard(() => (isDirty() ? 'Vos modifications des paramètres ne sont pas enregistrées.' : null), { save: () => save() });

  // Renvoie { ok, message } (utilisé aussi par « Publier » et en quittant l'écran) ; en cas d'échec, la saisie reste à l'écran.
  async function save() {
    saveButton.disabled = true;
    errorBox.hidden = true;
    const r = await api('PUT', '/api/settings', form.model);
    if (!r.ok) {
      errorBox.textContent = (r.data && r.data.message) || 'Enregistrement impossible.';
      errorBox.hidden = false;
      toast('Réglages non enregistrés : ' + errorBox.textContent, true);
      refreshSaveBar();
      return { ok: false, message: 'Réglages non enregistrés : ' + errorBox.textContent };
    }
    load(r.data);
    draw();
    await refreshStatus();
    toast('Réglages enregistrés : ils partiront au prochain envoi aux PC.');
    return { ok: true };
  }

  const content = h('div', { class: 'settings-content' });
  const toc = h('nav', { class: 'settings-toc', 'aria-label': 'Sections des paramètres' });

  function draw() {
    const formSections = settingsSections.filter((s) => !s.standalone);
    const otherSections = settingsSections.filter((s) => s.standalone);
    const sectionEl = (section) => {
      const body = h('div', { class: 'settings-section-body' });
      const el = h('section', { class: 'card settings-section', id: 'settings-' + section.id, 'aria-labelledby': 'settings-' + section.id + '-title' },
        h('div', { class: 'settings-section-head' },
          section.icon ? h('span', { class: 'settings-icon' }, icon(section.icon)) : null,
          h('div', {}, h('h2', { id: 'settings-' + section.id + '-title', text: section.title }), section.description ? h('p', { class: 'muted small-text', text: section.description }) : null)),
        body);
      Promise.resolve(section.render(body)).catch(() => body.replaceChildren(h('p', { class: 'warning-box', text: 'Cette section n\'a pas pu s\'afficher.' })));
      return el;
    };
    toc.replaceChildren(h('ul', {}, settingsSections.map((section) => h('li', {}, h('button', {
      type: 'button', class: 'toc-link',
      onclick: () => { const target = document.getElementById('settings-' + section.id); if (target) { target.scrollIntoView({ behavior: 'smooth', block: 'start' }); target.focus({ preventScroll: true }); } },
    }, section.icon ? icon(section.icon) : null, h('span', { text: section.title }))))));
    const sections = [...formSections.map(sectionEl), errorBox, saveBar, ...otherSections.map(sectionEl)];
    sections.forEach((el) => { if (el.classList.contains('settings-section')) el.tabIndex = -1; });
    content.replaceChildren(...sections);
    refreshSaveBar();
  }

  draw();
  main.replaceChildren(
    pageHeader({ title: 'Réglages', description: 'Réglages communs à toutes les signatures.', help: 'Les informations par défaut et le fuseau horaire s\'appliquent au prochain envoi aux PC : la pastille en haut de l\'écran indique ce qui est prêt à partir.' }),
    h('div', { class: 'settings-layout' }, toc, content));
}
