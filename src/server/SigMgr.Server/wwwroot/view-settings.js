import {
  FIELDS, h, api, toast, refreshStatus, frDate, frDateTime,
  pageHeader, field, switchInput, button, icon, badge, emptyState,
  settingsSections, registerSettingsSection, setLeaveGuard,
} from './core.js';

// ---------- vue : paramètres ----------
// Les sections sont enregistrées avec registerSettingsSection() (core.js) : le chantier « console partagée »
// remplace l'emplacement « Administrateurs » par sa propre section, sans modifier ce fichier.

const FIELD_LABELS = Object.fromEntries(FIELDS);
const DEFAULT_HELP = {
  company: 'Exemple : Exemple SA',
  telephone: 'Le standard : affiché quand une personne n\'a pas de téléphone',
  website: 'Exemple : www.exemple.fr',
  street: 'Exemple : 12 rue de la Paix',
  postalCode: 'Exemple : 75002',
  city: 'Exemple : Paris',
  country: 'Exemple : France',
  office: 'Exemple : Siège',
};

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
  description: 'Utilisées dans les signatures quand la fiche d\'une personne ne contient pas l\'information. Les fiches de l\'annuaire ne sont pas modifiées.',
  render(box) {
    const fields = form.loaded.defaultableFields || [];
    box.append(h('div', { class: 'form-grid' }, fields.map((key) => field({
      label: FIELD_LABELS[key] || key,
      optional: true,
      help: DEFAULT_HELP[key],
      control: bindText(h('input', { type: key === 'telephone' ? 'tel' : 'text', inputmode: key === 'website' ? 'url' : undefined, maxlength: 200, value: form.model.defaults[key] || '', 'data-default': key }), key, 'defaults'),
    }))));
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
  id: 'publication', order: 40, title: 'Publication', icon: 'publish',
  description: 'Comment la console vous accompagne quand vous publiez.',
  render(box) {
    box.append(
      h('p', { class: 'small-text', text: 'Avant chaque publication, la console affiche toujours le bilan : ce qui a été modifié, les adresses qui changent de signature et celles qui vont la perdre.' }),
      switchInput({ id: 'settings-remind', checked: form.model.remindUnpublished, label: 'Rappeler les modifications non publiées', description: 'Un bandeau jaune s\'affiche en haut des écrans tant qu\'une modification n\'est pas publiée.', onChange: (v) => { form.model.remindUnpublished = v; form.onChange(); } }));
  },
});

// Emplacement réservé : remplacé par la section du chantier « console partagée » (comptes administrateur).
registerSettingsSection({
  id: 'admins', order: 50, title: 'Administrateurs', icon: 'result', placeholder: true, standalone: true,
  description: 'Les personnes qui peuvent se connecter à la console.',
  render(box) {
    box.append(emptyState({ icon: 'result', title: 'Aucun compte nécessaire sur ce PC', text: 'En mode poste, la console n\'est accessible que depuis cet ordinateur. Les comptes administrateur arrivent avec la console partagée (installée sur un serveur).' }));
  },
});

registerSettingsSection({
  id: 'about', order: 90, title: 'À propos', icon: 'info', standalone: true,
  description: 'Informations utiles en cas de demande d\'assistance.',
  render(box) {
    const about = form.loaded.about || {};
    const item = (label, value, mono) => [h('dt', { text: label }), h('dd', { class: mono ? 'mono' : undefined, text: value || '—' })];
    box.append(h('dl', { class: 'about-list' },
      item('Identifiant d\'installation', about.installationId, true),
      item('Clé de publication', about.keyId, true),
      item('Dossier des données', about.workspace, true),
      item('Créée le', about.createdAtUtc ? frDateTime(about.createdAtUtc) : '')));
  },
});

export async function renderSettings(main) {
  const res = await api('GET', '/api/settings');
  if (!res.ok) {
    main.replaceChildren(pageHeader({ title: 'Paramètres' }), emptyState({ icon: 'error', title: 'Paramètres indisponibles', text: 'La console n\'a pas pu lire les paramètres. Rechargez la page.' }));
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
      toast('Paramètres non enregistrés : ' + errorBox.textContent, true);
      refreshSaveBar();
      return { ok: false, message: 'Paramètres non enregistrés : ' + errorBox.textContent };
    }
    load(r.data);
    draw();
    await refreshStatus();
    toast('Paramètres enregistrés.');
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
    pageHeader({ title: 'Paramètres', description: 'Réglages communs à toutes les signatures. Les informations par défaut et le fuseau horaire s\'appliquent à la prochaine publication.' }),
    h('div', { class: 'settings-layout' }, toc, content));
}
