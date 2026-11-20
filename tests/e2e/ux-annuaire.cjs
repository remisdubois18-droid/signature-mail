// Parcours UX de l'annuaire (chantier UX Annuaire) : annuaire de 3 000 personnes, recherche et filtres reflétés dans
// l'adresse, fiche de consultation (explication, aperçu, diffusion prévu / publié / postes), « Suivi indisponible »,
// retour contextuel, formulaire (groupes, erreur à côté du champ, saisie conservée, enregistrement proposé avant de
// publier), aperçu d'import avec 80 désactivations consultables, clavier, tablette.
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
  expect((await call('PUT', '/api/rules', rules)).status === 200, 'Affectation Conservatoire');
  expect((await call('POST', '/api/publish')).status === 200, 'Publication');
  // Un poste qui a signalé le compte de Camille sans avoir encore appliqué de version.
  const agentId = 'c'.repeat(32);
  expect((await call('POST', '/api/agent/checkin', { agentId, machine: 'PC-CONSERVATOIRE-07', user: 'cmartin', officeVersion: '16.0', accounts: ['camille.martin@ville.example'], activeVersion: 0, agentVersion: '0.1.0' })).status === 200, 'Présentation du poste');
  expect((await call('POST', '/api/agent/report', { agentId, appliedVersion: 0, corrections: 0, message: 'en attente', accounts: [{ account: 'camille.martin@ville.example', appliedAddress: null, signatureName: null, status: 'Unknown', detail: '' }], agentVersion: '0.1.0', strictMode: false })).status === 200, 'Compte rendu du poste');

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

  // Clavier : de la recherche jusqu'à la fiche, sans souris.
  await page.focus('#dir-search');
  await page.keyboard.press('Tab');
  expect(await page.evaluate(() => document.activeElement.id) === 'dir-filters', 'Tab : bouton Filtres');
  for (let i = 0; i < 12 && !(await page.evaluate(() => document.activeElement.classList.contains('dir-name'))); i++) await page.keyboard.press('Tab');
  const focused = await page.evaluate(() => document.activeElement.textContent);
  await page.keyboard.press('Enter');
  await page.waitForSelector('#dir-explain');
  expect((await page.textContent('h1')).includes(focused), 'Entrée sur un nom ouvre sa fiche');

  // Fiche de Camille : explication, aperçu, diffusion côte à côte.
  await page.goto(base + '#/directory?groupe=Conservatoire');
  await page.waitForSelector('.dir-table tbody tr');
  await page.click('.dir-table a.dir-name:has-text("Camille Martin")');
  await page.waitForSelector('#dir-explain .dir-explain-link');
  const explain = await page.textContent('#dir-explain');
  expect(explain.includes('Camille Martin reçoit la signature « Conservatoire » car Camille fait partie du groupe « Conservatoire »'), 'Explication : ' + explain);
  expect(explain.includes('est prioritaire sur « Tous les utilisateurs »'), 'Priorité expliquée');
  await page.waitForSelector('.dir-postes-table');
  expect((await page.textContent('.dir-postes-table')).includes('Aucune version signalée (la version 1 est publiée)'), 'Version 0 : jamais « à jour »');
  expect((await page.textContent('#dir-diag')).includes('Version publiée n° 1'), 'Tuile « version publiée »');
  expect((await page.textContent('#dir-diag')).includes('Version 1 signalée par 0 sur 1'), 'Tuile « postes »');
  await page.waitForTimeout(300);
  await page.screenshot({ path: shots + '/ux-annuaire-fiche.png', fullPage: true });

  // Lien vers l'affectation, puis retour à la fiche (contexte conservé).
  await page.click('#dir-explain a:has-text("Tous les utilisateurs")');
  await page.waitForFunction(() => location.hash.startsWith('#/rules'));
  // L'en-tête propose le retour à la fiche (et non plus à la liste).
  await page.waitForFunction(() => document.querySelector('#back-link').textContent.includes('fiche de Camille Martin'), null, { timeout: 10000 });
  await page.click('#back-link a');
  await page.waitForSelector('#dir-explain');
  expect((await page.textContent('h1')).includes('Camille Martin'), 'Retour à la fiche');
  // Retour à la liste filtrée par le lien « Annuaire » de la fiche.
  await page.click('#dir-back-list');
  await page.waitForFunction(() => location.hash.includes('groupe=Conservatoire'));

  // Lecture des postes en échec : « Suivi indisponible », jamais « aucun poste » ; « Réessayer » relit.
  await page.waitForSelector('.dir-table a.dir-name:has-text("Camille Martin")');
  await page.route('**/api/agents', (route) => route.fulfill({ status: 500, body: 'panne' }));
  await page.click('.dir-table a.dir-name:has-text("Camille Martin")');
  await page.waitForSelector('#dir-postes .unavailable-box', { timeout: 15000 }).catch(async (e) => {
    throw new Error('Suivi indisponible non affiché (' + await page.evaluate(() => location.hash) + ') : ' + await page.textContent('main'));
  });
  const unavailable = await page.textContent('#dir-postes');
  expect(unavailable.includes('Suivi indisponible') && !unavailable.includes('Aucun poste'), 'Panne de lecture des postes : ' + unavailable);
  expect((await page.textContent('#dir-diag')).includes('Suivi indisponible'), 'Tuile postes : suivi indisponible');
  await page.screenshot({ path: shots + '/ux-annuaire-suivi-indisponible.png' });
  await page.unroute('**/api/agents');
  await page.click('#dir-postes button:has-text("Réessayer")');
  await page.waitForSelector('.dir-postes-table');

  // Formulaire : erreur à côté du champ, saisie conservée ; « Publier » propose d'enregistrer d'abord.
  await page.click('#dir-edit');
  await page.waitForSelector('#dir-f-jobTitle');
  await page.fill('#dir-f-jobTitle', 'Professeure de piano et de solfège');
  await page.fill('#dir-aliases', 'pas-un-alias');
  await page.fill('#dir-groups', 'Orch');
  await page.keyboard.press('Enter');
  await page.click('#dir-save');
  await page.waitForSelector('#dir-aliases-erreur:not([hidden])');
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
  expect(saved.fields.jobTitle === 'Professeure de piano et de solfège' && saved.aliases.includes('c.martin@ville.example') && saved.groups.includes('Orch'), 'Enregistré avant la revue de publication');
  expect((await page.textContent('.review-dialog')).includes('Camille Martin'), 'La revue montre Camille (signature modifiée)');
  await page.click('.review-dialog button:has-text("Annuler")');

  // Import : 80 désactivations, toutes consultables avant de valider ; lignes en erreur isolées.
  const update = ['Adresse e-mail;Actif'];
  const disabled = lines.slice(3, 83).map((l) => l.split(';')[0]);
  for (const email of disabled) update.push(email + ';non');
  update.push('pas-une-adresse;oui', 'autre erreur;oui');
  await page.goto(base + '#/directory/import');
  await page.setInputFiles('#dir-file', { name: 'mise-a-jour.csv', mimeType: 'text/csv', buffer: Buffer.from('﻿' + update.join('\r\n') + '\r\n', 'utf8') });
  await page.click('button:has-text("Voir les changements")');
  await page.waitForSelector('.dir-review-filters');
  expect(await page.textContent('button.dir-counter.disabled strong') === '80', '80 désactivations');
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
  await noOverflow('fiche');
  await tablet.screenshot({ path: shots + '/ux-annuaire-tablette-fiche.png', fullPage: true });
  await tablet.click('#dir-edit');
  await tablet.waitForSelector('#dir-f-jobTitle');
  await noOverflow('formulaire');
  await tablet.screenshot({ path: shots + '/ux-annuaire-tablette-formulaire.png', fullPage: true });

  await browser.close();
  if (errors.length) throw new Error('Erreurs dans la console du navigateur : ' + errors.join(' | '));
  console.log('Parcours annuaire : OK (liste de 3 007 personnes affichée en ' + listMs + ' ms, recherche en ' + searchMs + ' ms)');
})().catch((e) => { console.error(e); process.exit(1); });
