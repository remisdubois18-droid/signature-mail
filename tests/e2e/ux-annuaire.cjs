// Parcours UX de « Personnes et services » (chantiers UX Annuaire, « Simple d'abord », puis refonte R3) : 3 000 personnes,
// recherche par nom, adresse ou service (service proposé, Entrée ouvre la fiche), filtres reflétés dans l'adresse, menu
// « Plus » (importer, Active Directory, exporter) au clavier, fiche de consultation (signature prévue avec sa bannière,
// pourquoi en une phrase, coordonnées utilisées avec « Corriger » qui ouvre le champ, ce que dit son PC et ce qu'il faut
// faire, détails prévu / envoyé / PC dépliés d'office en cas d'écart), « Suivi indisponible », retour contextuel,
// adresse directe vers un champ du formulaire, formulaire (champs courants, « Plus d'informations » déplié par une erreur,
// groupes, saisie conservée, enregistrement proposé avant d'envoyer aux PC), aperçu d'import avec 80 désactivations
// consultables, tablette.
// Usage : node tests/e2e/ux-annuaire.cjs <url-console> <dossier-captures>
const { chromium } = require('playwright');

const expect = (condition, message) => { if (!condition) throw new Error(message); };

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  const call = async (method, path, body, raw) => {
    const headers = { 'X-SigMgr-Csrf': '1' };
    if (!raw) headers['Content-Type'] = 'application/json';
    const r = await fetch(new URL(path, base), { method, headers, body: raw ? body : body ? JSON.stringify(body) : undefined });
    const text = await r.text();
    return { status: r.status, data: text ? JSON.parse(text) : null };
  };

  // ---------- données fictives : 3 000 agents d'une ville, un Conservatoire de 45 personnes ----------
  const first = ['Camille', 'Louise', 'Hugo', 'Léa', 'Nathan', 'Inès', 'Jules', 'Manon', 'Lucas', 'Chloé', 'Adam', 'Emma', 'Noah', 'Jade', 'Paul'];
  const last = ['Martin', 'Bernard', 'Dubois', 'Thomas', 'Robert', 'Richard', 'Petit', 'Durand', 'Leroy', 'Moreau', 'Simon', 'Laurent'];
  const services = ['Médiathèque', 'Musées', 'Sports', 'Urbanisme', 'Finances', 'Ressources humaines', 'Voirie', 'Petite enfance'];
  const lines = ['Adresse e-mail;Prénom;Nom;Fonction;Service;Téléphone;Mobile;Groupes;Type;Actif'];
  lines.push('camille.martin@ville.example;Camille;Martin;Professeure de piano;Conservatoire;+33 1 00 00 10 00;;Conservatoire|Culture;Utilisateur;oui');
  lines.push('conservatoire@ville.example;;;;Conservatoire;+33 1 00 00 10 01;;Conservatoire;Boîte partagée;oui');
  const conservatoire = [];
  for (let i = 0; i < 2998; i++) {
    const f = first[i % first.length]; const l = last[(i * 7) % last.length];
    const inConservatoire = i < 43;
    const service = inConservatoire ? 'Conservatoire' : services[i % services.length];
    const email = (f + '.' + l + i).toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '') + '@ville.example';
    if (inConservatoire) conservatoire.push(email);
    lines.push([email, f, l, 'Agent ' + service.toLowerCase(), service, '+33 1 00 ' + String(i % 100).padStart(2, '0') + ' 00 00', i % 3 ? '+33 6 00 00 00 ' + String(i % 100).padStart(2, '0') : '',
      (inConservatoire ? 'Conservatoire|Culture' : service) + '|Ville', 'Utilisateur', 'oui'].join(';'));
  }
  let r = await call('POST', '/api/directory/import/preview?mode=merge', lines.join('\r\n'), true);
  expect(r.status === 200 && r.data.added === 3000, 'Aperçu de l\'import de 3 000 personnes : ' + r.status);
  r = await call('POST', '/api/directory/changes/apply', { token: r.data.token, confirm: true });
  expect(r.status === 200, 'Application de l\'import');
  const template = (await call('POST', '/api/templates', { name: 'Conservatoire', copyFrom: 'classique' })).data;
  const rules = (await call('GET', '/api/rules')).data.rules;
  rules.splice(rules.length - 1, 0, { id: '', name: 'Conservatoire', priority: 0, enabled: true, target: { kind: 'Group', value: 'Conservatoire' }, exclusions: [], action: 'ApplyTemplate', templateId: template.id, lock: 'Enforced' });
  rules.forEach((x, i) => { x.priority = i + 1; });
  expect((await call('PUT', '/api/rules', rules)).status === 200, 'Destinataires Conservatoire');
  // Une bannière ajoutée sous la signature de tout le personnel, en place dès aujourd'hui.
  const today = new Date().toISOString().slice(0, 10);
  expect((await call('POST', '/api/ajouts', { rule: { id: '', name: 'Semaine de la mobilité', target: { kind: 'All' }, validFrom: today, draft: false }, template: { name: 'Semaine de la mobilité', blocks: [{ type: 'text', text: 'Venez à vélo !' }] } })).status === 200, 'Bannière');
  expect((await call('POST', '/api/publish')).status === 200, 'Envoi aux PC');
  // Un poste qui a signalé le compte de Camille sans avoir encore appliqué de version.
  const agentId = 'c'.repeat(32);
  expect((await call('POST', '/api/agent/checkin', { agentId, machine: 'PC-CONSERVATOIRE-07', user: 'cmartin', officeVersion: '16.0', accounts: ['camille.martin@ville.example'], activeVersion: 0, agentVersion: '0.1.0' })).status === 200, 'Présentation du poste');
  expect((await call('POST', '/api/agent/report', { agentId, appliedVersion: 0, corrections: 0, message: 'en attente', accounts: [{ account: 'camille.martin@ville.example', appliedAddress: null, signatureName: null, status: 'Unknown', detail: '' }], agentVersion: '0.1.0', strictMode: false })).status === 200, 'Compte rendu du poste');
  // Un poste à jour pour une autre personne du Conservatoire : sa diffusion se lit en une ligne, détails repliés.
  const upToDate = conservatoire[0];
  const okAgent = 'd'.repeat(32);
  expect((await call('POST', '/api/agent/checkin', { agentId: okAgent, machine: 'PC-CONSERVATOIRE-02', user: 'agent02', officeVersion: '16.0', accounts: [upToDate], activeVersion: 1, agentVersion: '0.1.0' })).status === 200, 'Présentation du poste à jour');
  expect((await call('POST', '/api/agent/report', { agentId: okAgent, appliedVersion: 1, corrections: 0, message: 'à jour', accounts: [{ account: upToDate, appliedAddress: upToDate, signatureName: 'Signature Manager', status: 'Installed', detail: 'signature installée' }], agentVersion: '0.1.0', strictMode: false })).status === 200, 'Compte rendu du poste à jour');

  const browser = await chromium.launch();
  const errors = [];
  const watch = (page) => {
    // Refus de validation (400 / 409) et panne simulée (500) : attendus dans ce parcours.
    page.on('console', (m) => { if (m.type() === 'error' && !/status of (400|409|500)/.test(m.text())) errors.push(m.text()); });
    page.on('pageerror', (e) => errors.push(e.message));
  };

  // ---------- ordinateur ----------
  const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  watch(page);
  const started = Date.now();
  await page.goto(base + '#/directory');
  await page.waitForSelector('.dir-table tbody tr');
  const listMs = Date.now() - started;
  expect(/3\s007 personnes/.test(await page.textContent('#dir-count')), 'Compteur de 3 007 personnes : ' + await page.textContent('#dir-count'));
  expect(await page.locator('.dir-table tbody tr').count() === 100, 'Affichage progressif : 100 lignes d\'abord');
  await page.waitForFunction(() => ![...document.querySelectorAll('.dir-signature')].some((c) => c.textContent === '…'), null, { timeout: 15000 });
  await page.click('#dir-more');
  expect(await page.locator('.dir-table tbody tr').count() === 200, '« Afficher 100 de plus »');
  await page.screenshot({ path: shots + '/ux-annuaire-liste.png' });

  // En-tête simplifié : un titre, « Ajouter une personne » et « Plus » ; plus d'onglets ni de paragraphe d'explication.
  expect(await page.locator('[role="tablist"]').count() === 0, 'Plus d\'onglets sur l\'annuaire');
  expect(await page.locator('.page-head p.muted').count() === 0, 'Pas de paragraphe d\'explication sous le titre');
  expect(await page.locator('.dir-table thead th').count() === 3, 'Liste : trois colonnes');
  expect(await page.locator('.dir-table tbody .pill:has-text("Active")').count() === 0, 'Pas d\'étiquette « Active » répétée sur chaque ligne');
  // Menu « Plus » au clavier : flèche bas ouvre sur la première action, Échap referme et rend le focus au bouton.
  await page.focus('#dir-actions');
  await page.keyboard.press('ArrowDown');
  expect(await page.evaluate(() => document.activeElement.id) === 'dir-menu-import', 'Menu « Plus » : focus sur « Importer un fichier »');
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('ArrowDown');
  expect(await page.evaluate(() => document.activeElement.id) === 'dir-menu-export', 'Menu « Plus » : flèches');
  await page.screenshot({ path: shots + '/ux-annuaire-menu-plus.png' });
  await page.keyboard.press('Escape');
  expect(await page.isHidden('#dir-menu-import') && await page.evaluate(() => document.activeElement.id) === 'dir-actions', 'Échap ferme le menu');
  // Exporter depuis le menu : le fichier est bien proposé au téléchargement.
  await page.click('#dir-actions');
  const [download] = await Promise.all([page.waitForEvent('download'), page.click('#dir-menu-export')]);
  expect(/\.csv$/i.test(download.suggestedFilename()), 'Export depuis le menu : ' + download.suggestedFilename());

  // Recherche immédiate puis filtre dans le panneau, reflétés dans l'adresse.
  const t0 = Date.now();
  await page.fill('#dir-search', 'camille martin');
  await page.waitForFunction(() => location.hash.includes('q=camille'));
  const searchMs = Date.now() - t0;
  await page.fill('#dir-search', '');
  await page.click('#dir-filters');
  await page.waitForSelector('dialog.side-panel');
  await page.selectOption('#dir-filter-groupe', 'Conservatoire');
  await page.screenshot({ path: shots + '/ux-annuaire-filtres.png' });
  await page.click('dialog.side-panel button.primary');
  await page.waitForFunction(() => location.hash.includes('groupe=Conservatoire'));
  expect(/45 personnes sur 3\s007/.test(await page.textContent('#dir-count')), 'Groupe Conservatoire : 45 personnes');
  expect((await page.textContent('#dir-filters')).includes('1'), 'Nombre de filtres actifs sur le bouton');

  // Recherche par service : le service est proposé, un clic l'affiche en entier.
  await page.click('.dir-chip');
  await page.fill('#dir-search', 'conserv');
  await page.waitForSelector('#dir-suggest button[data-kind="service"]:has-text("Service Conservatoire")');
  await page.screenshot({ path: shots + '/ux-annuaire-recherche-service.png' });
  await page.click('#dir-suggest button[data-kind="service"]');
  await page.waitForFunction(() => location.hash.includes('service=Conservatoire'));
  expect(/45 personnes sur 3\s007/.test(await page.textContent('#dir-count')), 'Service Conservatoire : 45 personnes');
  expect(await page.inputValue('#dir-search') === '', 'La recherche laisse place au filtre du service');
  // Va droit au but : une seule personne correspond → Entrée ouvre sa fiche.
  await page.click('.dir-chip');
  await page.fill('#dir-search', 'camille.martin@ville');
  await page.waitForFunction(() => /^1 personne/.test(document.querySelector('#dir-count').textContent));
  expect((await page.textContent('#dir-count')).includes('Entrée pour ouvrir sa fiche'), 'Indication « Entrée »');
  await page.press('#dir-search', 'Enter');
  await page.waitForSelector('#dir-explain');
  expect((await page.textContent('h1')) === 'Camille Martin', 'Entrée : fiche de la seule personne trouvée');
  await page.goto(base + '#/directory?groupe=Conservatoire');
  await page.waitForSelector('.dir-table tbody tr');

  // Clavier : de la recherche jusqu'à la fiche, sans souris.
  await page.focus('#dir-search');
  await page.keyboard.press('Tab');
  expect(await page.evaluate(() => document.activeElement.id) === 'dir-filters', 'Tab : bouton Filtres');
  for (let i = 0; i < 12 && !(await page.evaluate(() => document.activeElement.classList.contains('dir-name'))); i++) await page.keyboard.press('Tab');
  const focused = await page.evaluate(() => document.activeElement.textContent);
  await page.keyboard.press('Enter');
  await page.waitForSelector('#dir-explain');
  expect((await page.textContent('h1')).includes(focused), 'Entrée sur un nom ouvre sa fiche');

  // Fiche de Camille : signature prévue (avec sa bannière), pourquoi, coordonnées utilisées, ce que dit son PC.
  await page.goto(base + '#/directory?groupe=Conservatoire');
  await page.waitForSelector('.dir-table tbody tr');
  await page.click('.dir-table a.dir-name:has-text("Camille Martin")');
  await page.waitForSelector('#dir-explain .dir-explain-link');
  expect((await page.textContent('#dir-sig-title')) === 'Signature prévue', 'Titre « Signature prévue »');
  await page.waitForSelector('.dir-sheet-signature .dir-preview iframe');
  const explain = await page.textContent('#dir-explain');
  expect(explain.includes('Pourquoi : Camille Martin reçoit la signature « Conservatoire » parce que Camille fait partie du groupe Conservatoire.'), 'Explication : ' + explain);
  expect(explain.includes('la ligne « Conservatoire » est la première qui concerne Camille : elle passe avant « Tous les utilisateurs »'), 'Ordre expliqué : ' + explain);
  expect((await page.textContent('#dir-banners')).includes('La bannière « Semaine de la mobilité » est ajoutée dessous'), 'Bannière ajoutée sous la signature');
  // Coordonnées utilisées dans la signature, chacune avec « Corriger » ou « Ajouter » (champ ciblé du formulaire).
  await page.waitForSelector('#dir-coordonnees .dir-coord[data-field="telephone"]');
  expect((await page.textContent('#dir-coordonnees .dir-coord[data-field="telephone"]')).includes('+33 1 00 00 10 00'), 'Téléphone utilisé dans la signature');
  expect((await page.getAttribute('#dir-coordonnees .dir-coord[data-field="telephone"] a.dir-fix', 'href')).includes('champ=telephone'), 'Corriger le téléphone : lien direct vers le champ');
  expect((await page.textContent('#dir-coordonnees .dir-coord[data-field="mobile"]')).includes('vide : n\'apparaît pas dans sa signature'), 'Mobile vide expliqué');
  // PC en retard : la ligne d'état le dit, la carte « Sur son PC » explique et dit quoi faire ; détails ouverts d'office.
  await page.waitForSelector('.dir-postes-table');
  expect((await page.textContent('#dir-diffusion-line')).includes('Son PC n\'a pas encore confirmé l\'envoi n° 1.'), 'Ligne d\'état : ' + await page.textContent('#dir-diffusion-line'));
  const pc = await page.textContent('#dir-pc');
  expect(pc.includes('Dernier envoi aux PC : envoi du') && pc.includes('(n° 1)'), 'Envoi nommé par sa date : ' + pc);
  expect(pc.includes('PC-CONSERVATOIRE-07 n\'a encore reçu aucun envoi') && pc.includes('Ce qu\'il faut faire'), 'Son PC et ce qu\'il faut faire : ' + pc);
  expect(await page.getAttribute('#dir-diffusion-toggle', 'aria-expanded') === 'true', 'Détails ouverts d\'office en cas d\'écart');
  expect(await page.locator('.dir-sheet-sub .pill').count() === 0, 'Pas d\'étiquette « Active / Utilisateur » sur une fiche ordinaire');
  expect((await page.textContent('.dir-postes-table')).includes('Aucun envoi reçu (le n° 1 est parti)'), 'Aucun envoi : jamais « à jour »');
  // Personnes ciblées (prévu) et PC confirmés (constaté) : deux tuiles distinctes.
  expect((await page.textContent('#dir-diag')).includes('Prévu par la console'), 'Tuile « prévu »');
  expect((await page.textContent('#dir-diag')).includes('Dernier envoi (n° 1)'), 'Tuile « dernier envoi »');
  expect((await page.textContent('#dir-diag')).includes('Envoi n° 1 confirmé par 0 PC sur 1'), 'Tuile « son PC »');
  // « Voir « Sur son PC » » amène à la carte du PC.
  await page.click('#dir-diffusion-line .dir-see-pc');
  await page.waitForFunction(() => document.activeElement && document.activeElement.id === 'dir-diff-title');
  await page.waitForTimeout(300);
  await page.screenshot({ path: shots + '/ux-annuaire-fiche.png', fullPage: true });
  // Coordonnées compactes : société, adresse, origine… dans « Plus d'informations ».
  expect(await page.isHidden('#dir-more-info dd'), 'Informations secondaires repliées');
  await page.click('#dir-more-info summary');
  expect((await page.textContent('#dir-more-info')).includes('Importée d\'un fichier'), 'Origine des données dans « Plus d\'informations »');
  // « Corriger » le téléphone : le formulaire s'ouvre, curseur dans le champ.
  await page.click('#dir-coordonnees .dir-coord[data-field="telephone"] a.dir-fix');
  await page.waitForFunction(() => document.activeElement && document.activeElement.id === 'dir-f-telephone');
  expect(await page.locator('.dir-field-target #dir-f-telephone').count() === 1, 'Champ ciblé mis en évidence');
  await page.screenshot({ path: shots + '/ux-annuaire-champ-cible.png' });
  // Adresse directe vers un champ replié (« Plus d'informations ») : la section s'ouvre.
  await page.goto(base + '#/directory?personne=' + encodeURIComponent('camille.martin@ville.example') + '&modifier=1&champ=ville');
  await page.waitForFunction(() => document.activeElement && document.activeElement.id === 'dir-f-city');
  expect(await page.evaluate(() => document.getElementById('dir-form-more').open), '« Plus d\'informations » ouvert pour le champ demandé');
  await page.click('a.btn-link:has-text("Annuler")');
  await page.waitForSelector('#dir-explain');

  // Lien vers l'affectation, puis retour à la fiche (contexte conservé).
  await page.click('#dir-explain a:has-text("Tous les utilisateurs")');
  await page.waitForFunction(() => location.hash.startsWith('#/rules'));
  // L'en-tête propose le retour à la fiche (et non plus à la liste).
  await page.waitForFunction(() => document.querySelector('#back-link').textContent.includes('fiche de Camille Martin'), null, { timeout: 10000 });
  await page.click('#back-link a');
  await page.waitForSelector('#dir-explain');
  expect((await page.textContent('h1')).includes('Camille Martin'), 'Retour à la fiche');
  // Retour à la liste filtrée par le lien « Personnes et services » de la fiche.
  await page.click('#dir-back-list');
  await page.waitForFunction(() => location.hash.includes('groupe=Conservatoire'));

  // PC à jour : une ligne verte, l'heure de confirmation, détails repliés (consultables d'un clic).
  await page.waitForSelector('.dir-table tbody tr');
  await page.goto(base + '#/directory?personne=' + encodeURIComponent(upToDate));
  await page.waitForSelector('#dir-diffusion-line .dir-line.ok');
  expect((await page.textContent('#dir-diffusion-line')).includes('À jour sur son PC : l\'envoi n° 1 est confirmé.'), 'Ligne verte : ' + await page.textContent('#dir-diffusion-line'));
  expect(/PC-CONSERVATOIRE-02 a confirmé l'envoi n° 1 aujourd'hui à \d+ h \d\d\./.test(await page.textContent('#dir-pc')), 'Heure de confirmation : ' + await page.textContent('#dir-pc'));
  expect(await page.isHidden('#dir-diag'), 'Détails repliés quand tout va bien');
  await page.click('#dir-diffusion-toggle');
  await page.waitForSelector('#dir-postes .dir-postes-table');
  expect((await page.textContent('#dir-diag')).includes('Envoi n° 1 confirmé par 1 PC sur 1'), 'Détails : envoi confirmé');
  await page.goto(base + '#/directory?groupe=Conservatoire');

  // Lecture des PC en échec : « Suivi indisponible » visible dans la ligne, jamais « aucun PC » ; « Réessayer » relit.
  await page.waitForSelector('.dir-table a.dir-name:has-text("Camille Martin")');
  await page.route('**/api/agents', (route) => route.fulfill({ status: 500, body: 'panne' }));
  await page.click('.dir-table a.dir-name:has-text("Camille Martin")');
  await page.waitForSelector('#dir-diffusion-line .unavailable-box', { timeout: 15000 }).catch(async (e) => {
    throw new Error('Suivi indisponible non affiché (' + await page.evaluate(() => location.hash) + ') : ' + await page.textContent('main'));
  });
  const unavailable = await page.textContent('#dir-diffusion');
  expect(unavailable.includes('Suivi indisponible') && !unavailable.includes('Aucun PC'), 'Panne de lecture des PC : ' + unavailable);
  expect((await page.textContent('#dir-diag')).includes('Suivi indisponible'), 'Tuile postes : suivi indisponible');
  expect((await page.textContent('#dir-explain')).includes('Camille Martin reçoit la signature'), 'La fiche reste lisible pendant la panne');
  await page.waitForSelector('#dir-coordonnees .dir-coord[data-field="telephone"]');
  expect((await page.textContent('#dir-coordonnees')).includes('Téléphone'), 'Les coordonnées restent lisibles pendant la panne');
  await page.screenshot({ path: shots + '/ux-annuaire-suivi-indisponible.png' });
  await page.unroute('**/api/agents');
  await page.click('#dir-diffusion-line button:has-text("Réessayer")');
  await page.waitForSelector('.dir-postes-table');

  // Formulaire : erreur à côté du champ, saisie conservée ; « Envoyer aux PC » propose d'enregistrer d'abord.
  await page.click('#dir-edit');
  await page.waitForSelector('#dir-f-jobTitle');
  await page.fill('#dir-f-jobTitle', 'Professeure de piano et de solfège');
  // Les alias sont dans « Plus d'informations » ; une erreur sur ce champ rouvre la section repliée.
  expect(await page.isHidden('#dir-aliases'), 'Alias repliés dans « Plus d\'informations »');
  await page.click('#dir-form-more summary');
  await page.fill('#dir-aliases', 'pas-un-alias');
  await page.click('#dir-form-more summary');
  await page.fill('#dir-groups', 'Orch');
  await page.keyboard.press('Enter');
  await page.click('#dir-save');
  await page.waitForSelector('#dir-aliases-erreur:not([hidden])');
  expect(await page.evaluate(() => document.activeElement.id) === 'dir-aliases', 'Focus sur le champ en erreur, section rouverte');
  expect((await page.textContent('#dir-aliases-erreur')).includes('Alias invalide'), 'Erreur à côté du champ alias');
  expect(await page.inputValue('#dir-f-jobTitle') === 'Professeure de piano et de solfège', 'Saisie conservée après une erreur');
  expect((await page.locator('.grp-chip').allTextContents()).some((t) => t.includes('Orch')), 'Groupe créé conservé');
  await page.screenshot({ path: shots + '/ux-annuaire-formulaire-erreur.png', fullPage: true });
  await page.fill('#dir-aliases', 'c.martin@ville.example');
  await page.click('#publish-button');
  await page.waitForSelector('dialog button[data-choice="save"]');
  await page.click('dialog button[data-choice="save"]');
  await page.waitForSelector('.review-dialog');
  const saved = (await call('GET', '/api/directory')).data.find((p) => p.email === 'camille.martin@ville.example');
  expect(saved.fields.jobTitle === 'Professeure de piano et de solfège' && saved.aliases.includes('c.martin@ville.example') && saved.groups.includes('Orch'), 'Enregistré avant le bilan d\'envoi');
  expect((await page.textContent('.review-dialog')).includes('Camille Martin'), 'Le bilan d\'envoi montre Camille (signature modifiée)');
  await page.click('.review-dialog button:has-text("Annuler")');

  // Import : 80 désactivations, toutes consultables avant de valider ; lignes en erreur isolées.
  const update = ['Adresse e-mail;Actif'];
  const disabled = lines.slice(3, 83).map((l) => l.split(';')[0]);
  for (const email of disabled) update.push(email + ';non');
  update.push('pas-une-adresse;oui', 'autre erreur;oui');
  // Importer : depuis le menu « Plus » de Personnes et services.
  await page.goto(base + '#/directory');
  await page.waitForSelector('.dir-table tbody tr');
  await page.click('#dir-actions');
  await page.click('#dir-menu-import');
  await page.waitForFunction(() => location.hash === '#/directory/import');
  await page.waitForSelector('#dir-file');
  expect(await page.isHidden('input[name="dir-mode"][value="replace"]'), 'Mode d\'import replié dans « Plus d\'options »');
  await page.setInputFiles('#dir-file', { name: 'mise-a-jour.csv', mimeType: 'text/csv', buffer: Buffer.from('﻿' + update.join('\r\n') + '\r\n', 'utf8') });
  await page.click('button:has-text("Voir les changements")');
  await page.waitForSelector('.dir-review-filters');
  expect(await page.textContent('button.dir-counter.disabled strong') === '80', '80 désactivations');
  expect(await page.locator('button.dir-counter.added').count() === 0, 'Compteurs vides masqués');
  expect(await page.isVisible('#dir-apply.primary') && !(await page.getAttribute('#dir-preview', 'class')).includes('primary'), 'Une seule action principale : « Valider ces changements »');
  await page.click('.dir-review-loss button');
  await page.waitForFunction(() => document.querySelectorAll('.dir-changes tbody tr').length === 80);
  const listed = await page.locator('.dir-changes tbody tr td:nth-child(2) .muted').allTextContents();
  expect(disabled.every((e) => listed.includes(e)), 'Les 80 désactivations sont listées nominativement');
  await page.screenshot({ path: shots + '/ux-annuaire-import-desactivations.png' });
  await page.click('button.dir-counter.issues');
  await page.waitForSelector('.dir-changes tbody tr:has-text("Ligne")');
  expect((await call('GET', '/api/status')).data.persons === 3007, 'Rien n\'est modifié avant validation');
  await page.close();

  // ---------- tablette ----------
  const tablet = await browser.newPage({ viewport: { width: 820, height: 1180 } });
  watch(tablet);
  const noOverflow = async (what) => expect(await tablet.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1), 'Débordement horizontal sur tablette : ' + what);
  await tablet.goto(base + '#/directory');
  await tablet.waitForSelector('.dir-table tbody tr');
  await noOverflow('liste');
  await tablet.screenshot({ path: shots + '/ux-annuaire-tablette-liste.png' });
  await tablet.goto(base + '#/directory?personne=' + encodeURIComponent('camille.martin@ville.example'));
  await tablet.waitForSelector('.dir-postes-table');
  await tablet.click('#dir-person-actions');
  await tablet.waitForSelector('#dir-toggle');
  await noOverflow('menu de la fiche');
  await tablet.keyboard.press('Escape');
  await noOverflow('fiche');
  await tablet.screenshot({ path: shots + '/ux-annuaire-tablette-fiche.png', fullPage: true });
  await tablet.click('#dir-edit');
  await tablet.waitForSelector('#dir-f-jobTitle');
  await tablet.click('#dir-form-more summary');
  await noOverflow('formulaire');
  await tablet.screenshot({ path: shots + '/ux-annuaire-tablette-formulaire.png', fullPage: true });
  await tablet.goto(base + '#/directory/ad');
  await tablet.waitForSelector('#ad-server');
  await noOverflow('Active Directory');

  await browser.close();
  if (errors.length) throw new Error('Erreurs dans la console du navigateur : ' + errors.join(' | '));
  console.log('Parcours Personnes et services : OK (liste de 3 007 personnes affichée en ' + listMs + ' ms, recherche en ' + searchMs + ' ms)');
})().catch((e) => { console.error(e); process.exit(1); });
