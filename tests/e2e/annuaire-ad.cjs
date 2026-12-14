// Parcours de l'écran « Personnes et services » dans Chromium (chantier annuaire-ad, « Simple d'abord », puis refonte R3) :
// recherche, ajout, modification (coordonnées utilisées dans la signature), désactivation et suppression (menu « Plus »
// de la fiche), import avec aperçu et synchronisation avec l'Active Directory (menu « Plus » de la liste).
// Usage : node tests/e2e/annuaire-ad.cjs <url-console> <dossier-captures>
// Si SIGMGR_LDAP_TEST=hôte:port désigne l'OpenLDAP de test (tools/ldap-test-server.sh start), synchronisation réelle en plus.
const { chromium } = require('playwright');

function check(condition, message) {
  if (!condition) throw new Error(message);
}

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1360, height: 900 } });
  const errors = [];
  // Les refus de validation (400 / 409) sont attendus dans ce parcours : le navigateur les signale, ce ne sont pas des erreurs.
  page.on('console', (m) => { if (m.type() === 'error' && !/status of (400|409)/.test(m.text())) errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(e.message));
  const rows = () => page.locator('.dir-panel tbody tr');
  const fiche = async (name) => { await page.click('.dir-table a.dir-name:has-text("' + name + '")'); await page.waitForSelector('#dir-explain'); };
  // Actions secondaires : menu « Plus » de l'en-tête (annuaire ou fiche).
  const menu = async (trigger, item) => { await page.click(trigger); await page.click(item); };

  // 1. Liste et recherche, filtres dans un panneau (reflétés dans l'adresse).
  await page.goto(base + '#/directory');
  await page.waitForSelector('.dir-panel tbody tr');
  check(await rows().count() === 7, 'Annuaire de démonstration : 7 personnes attendues');
  await page.fill('#dir-search', 'ventes');
  await page.waitForFunction(() => document.querySelectorAll('.dir-panel tbody tr').length === 2);
  check((await page.evaluate(() => location.hash)).includes('q=ventes'), 'La recherche doit être dans l\'adresse');
  await page.fill('#dir-search', '');
  await page.waitForFunction(() => document.querySelectorAll('.dir-panel tbody tr').length === 7);
  await page.click('#dir-filters');
  await page.selectOption('#dir-filter-type', 'SharedMailbox');
  await page.click('dialog.side-panel button.primary');
  await page.waitForFunction(() => document.querySelectorAll('.dir-panel tbody tr').length === 1);
  await page.click('.dir-chip');
  await page.waitForFunction(() => document.querySelectorAll('.dir-panel tbody tr').length === 7);
  await page.screenshot({ path: shots + '/annuaire-liste.png', fullPage: true });

  // 2. Ajout d'une personne (adresse invalide d'abord : message à côté du champ, saisie conservée).
  await page.click('#dir-add');
  await page.waitForSelector('#dir-email');
  await page.fill('#dir-email', 'pas-une-adresse');
  await page.fill('#dir-f-givenName', 'Marie');
  await page.click('#dir-save');
  await page.waitForSelector('#dir-email-erreur:not([hidden])');
  check(await page.inputValue('#dir-f-givenName') === 'Marie', 'La saisie doit être conservée après une erreur');
  await page.fill('#dir-email', 'marie.durand@exemple.fr');
  await page.fill('#dir-f-surname', 'Durand');
  await page.fill('#dir-f-jobTitle', 'Comptable');
  await page.fill('#dir-f-telephone', '+33 1 00 00 00 01');
  await page.fill('#dir-groups', 'Finance');
  await page.keyboard.press('Enter');
  await page.fill('#dir-groups', 'Siè');
  await page.waitForSelector('.grp-option:has-text("Siège")');
  await page.keyboard.press('Enter');
  check(await page.locator('.grp-chip').count() === 2, 'Deux groupes choisis');
  await page.click('#dir-form-more summary');
  await page.click('form button:has-text("Ajouter un champ")');
  await page.locator('.dir-custom input').nth(0).fill('matricule');
  await page.locator('.dir-custom input').nth(1).fill('A-0042');
  await page.screenshot({ path: shots + '/annuaire-fiche.png' });
  await page.click('#dir-save');
  await page.waitForSelector('h1:has-text("Marie Durand")');
  await page.waitForSelector('#dir-explain');
  // Coordonnées utilisées dans sa signature, chacune corrigeable ; personne nouvelle : elle partira au prochain envoi.
  await page.waitForSelector('#dir-coordonnees .dir-coord[data-field="telephone"]:has-text("+33 1 00 00 00 01")');
  check((await page.innerText('#dir-pc')).includes('Rien n\'a encore été envoyé aux PC'), 'Sur son PC : rien d\'envoyé encore');

  // 3. Modification depuis la fiche.
  await page.click('#dir-edit');
  await page.waitForSelector('#dir-f-jobTitle');
  check(await page.inputValue('#dir-f-jobTitle') === 'Comptable', 'Fonction non chargée');
  await page.fill('#dir-f-jobTitle', 'Cheffe comptable');
  await page.click('#dir-save');
  await page.waitForSelector('#dir-coordonnees .dir-coord[data-field="jobTitle"]:has-text("Cheffe comptable")');

  // 4. Désactivation puis suppression (menu « Plus » de la fiche, fenêtres de confirmation).
  await menu('#dir-person-actions', '#dir-toggle');
  await page.click('dialog button.primary:has-text("Désactiver")');
  await page.waitForSelector('.dir-sheet-sub .pill:has-text("Désactivée")');
  await menu('#dir-person-actions', '#dir-delete');
  await page.click('dialog button:has-text("Annuler")');
  check(await page.locator('h1:has-text("Marie Durand")').count() === 1, 'Annuler ne doit rien supprimer');
  await menu('#dir-person-actions', '#dir-delete');
  await page.click('dialog button.danger-solid:has-text("Supprimer")');
  await page.waitForSelector('.dir-table tbody tr');
  await page.waitForFunction(() => ![...document.querySelectorAll('.dir-panel tbody tr')].some((r) => r.textContent.includes('Marie Durand')));

  // 5. Import avec aperçu : rien ne change avant validation.
  await menu('#dir-actions', '#dir-menu-import');
  await page.waitForSelector('#dir-file');
  const csv = '﻿Adresse e-mail;Prénom;Nom;Fonction;Groupes\r\nalice.martin@exemple.fr;Alice;Martin;Directrice de la communication;Communication|Siège\r\nhugo.lambert@exemple.fr;Hugo;Lambert;Comptable;Finance\r\nligne-invalide;;;;\r\n';
  await page.setInputFiles('#dir-file', { name: 'annuaire.csv', mimeType: 'text/csv', buffer: Buffer.from(csv, 'utf8') });
  await page.click('button:has-text("Voir les changements")');
  await page.waitForSelector('.dir-counter.added');
  check(await page.textContent('.dir-counter.added strong') === '1', 'Un ajout attendu');
  check(await page.textContent('.dir-counter.updated strong') === '1', 'Une modification attendue');
  check((await page.textContent('.dir-changes')).includes('Chargée de communication → Directrice de la communication'), 'Détail du changement absent');
  await page.screenshot({ path: shots + '/annuaire-apercu-import.png', fullPage: true });
  let status = await (await page.request.get(base + 'api/status')).json();
  check(status.persons === 7, 'Aucune modification avant validation');
  await page.click('button:has-text("Valider ces changements")');
  await page.waitForSelector('.dir-panel tbody tr:has-text("Hugo Lambert")');
  // La ligne peut apparaître avant la fin de l'enregistrement : on attend que la console compte la nouvelle personne.
  for (let i = 0; i < 50; i++) {
    status = await (await page.request.get(base + 'api/status')).json();
    if (status.persons === 8) break;
    await page.waitForTimeout(200);
  }
  check(status.persons === 8, '8 personnes après validation : ' + status.persons);

  // 6. Active Directory : réglage invalide refusé, serveur injoignable expliqué, mot de passe jamais renvoyé.
  await menu('#dir-actions', '#dir-menu-ad');
  await page.waitForSelector('#ad-server');
  check((await page.textContent('h1')) === 'Synchronisation avec l\'Active Directory', 'Titre de l\'écran Active Directory');
  check((await page.textContent('#ad-status')).includes('n\'est pas configurée'), 'État : synchronisation non configurée');
  check(await page.locator('#ad-sync').count() === 0, 'Pas de « Synchroniser maintenant » tant que la synchronisation n\'est pas activée');
  await page.check('#ad-enabled');
  await page.fill('#ad-server', 'ldap://dc1.exemple.fr');
  await page.fill('#ad-base', 'DC=exemple,DC=fr');
  await page.fill('#ad-user', 'lecture-signatures@exemple.fr');
  await page.fill('#ad-password', 'Secret-Fictif-123');
  await page.click('button:has-text("Enregistrer les réglages")');
  await page.waitForSelector('.dir-panel .issues li.error:has-text("Nom de serveur invalide")');
  await page.fill('#ad-server', '127.0.0.1');
  await page.selectOption('#ad-security', 'Ldaps');
  await page.fill('#ad-port', '1');
  await page.click('button:has-text("Tester la connexion")');
  await page.waitForSelector('.dir-panel .issues li.error', { timeout: 60000 });
  await page.click('button:has-text("Enregistrer les réglages")');
  await page.waitForSelector('#ad-status:has-text("Synchronisation activée")');
  check((await page.getAttribute('#ad-password', 'placeholder')).includes('Enregistré'), 'Mot de passe enregistré (indiqué dans le champ)');
  check(await page.isVisible('#ad-sync.primary'), '« Synchroniser maintenant » devient l\'action principale');
  check(await page.isVisible('#ad-server'), 'Les réglages restent ouverts après « Enregistrer »');
  const adState = await (await page.request.get(base + 'api/directory/ad')).text();
  check(!adState.includes('Secret-Fictif-123'), 'Le mot de passe ne doit jamais être renvoyé');
  check(await page.inputValue('#ad-password') === '', 'Le champ mot de passe doit rester vide');
  await page.click('summary:has-text("Réglages avancés")');
  await page.screenshot({ path: shots + '/annuaire-active-directory.png', fullPage: true });

  // 7. Synchronisation réelle avec l'OpenLDAP de test, si disponible.
  const target = process.env.SIGMGR_LDAP_TEST;
  if (target) {
    const [host, port] = target.split(':');
    await page.selectOption('#ad-flavor', 'OpenLdap');
    await page.fill('#ad-server', host);
    await page.selectOption('#ad-security', 'None');
    await page.fill('#ad-port', port);
    await page.fill('#ad-user', 'cn=lecture-signatures,ou=Comptes,dc=exemple,dc=fr');
    await page.fill('#ad-password', 'Lecture-Test-2026!');
    await page.fill('#ad-base', 'dc=exemple,dc=fr');
    await page.fill('#ad-ous', 'ou=Personnel,dc=exemple,dc=fr\nou=Prestataires,dc=exemple,dc=fr');
    await page.click('button:has-text("Tester la connexion")');
    await page.waitForSelector('.dir-panel .ok-box:has-text("Connexion réussie : 7 personne(s)")', { timeout: 30000 });
    await page.click('button:has-text("Enregistrer les réglages")');
    await page.waitForSelector('#ad-status:has-text("Synchronisation activée")');
    await page.click('#ad-sync');
    await page.waitForSelector('.dir-counter.added', { timeout: 30000 });
    await page.screenshot({ path: shots + '/annuaire-apercu-ad.png', fullPage: true });
    await page.click('button:has-text("Valider ces changements")');
    await page.waitForSelector('#ad-history summary');
    await page.click('#ad-history summary');
    await page.waitForSelector('.dir-panel tbody tr .pill:has-text("appliquée")');
    await page.click('.nav-item[data-view="directory"]');
    await page.waitForSelector('.dir-panel tbody tr:has-text("Gaëlle Roux") .pill.dir-ad');
    await fiche('Chloé Dubois');
    // Coordonnées venues de l'Active Directory : pré-remplies, modifiables (la correction est gardée aux synchronisations).
    await page.waitForSelector('#dir-coordonnees .dir-coord[data-field="jobTitle"]');
    check((await page.innerText('#dir-coordonnees .dir-coord[data-field="jobTitle"]')).includes('pré-rempli par l\'annuaire de l\'organisation'), 'Fonction pré-remplie par l\'Active Directory');
    check(await page.locator('#dir-coordonnees .dir-coord[data-field="jobTitle"] a.dir-fix').count() === 1, '« Corriger » pour une coordonnée venue de l\'Active Directory');
    await page.click('#dir-edit');
    await page.waitForSelector('#dir-f-jobTitle');
    check(!(await page.evaluate(() => document.getElementById('dir-f-jobTitle').readOnly)), 'Fonction venue de l\'AD : modifiable');
    check(await page.evaluate(() => document.getElementById('dir-email').readOnly), 'Adresse tenue par l\'AD : lecture seule');
    check(await page.inputValue('#dir-f-jobTitle') === 'Directrice générale', 'Fonction reprise de l\'annuaire');
    check((await page.textContent('#dir-f-jobTitle-aide')).includes('attribut « title »'), 'Attribut AD à corriger indiqué');
    check(!(await page.isDisabled('#dir-kind')), 'Le type reste modifiable');
    await page.screenshot({ path: shots + '/annuaire-fiche-ad.png' });
    await page.click('a.btn-link:has-text("Annuler")');
    console.log('   (synchronisation OpenLDAP réelle vérifiée)');
  }

  // 8. Petit écran : pas de débordement horizontal de la page.
  await page.setViewportSize({ width: 420, height: 900 });
  await page.goto(base + '#/directory');
  await page.waitForSelector('.dir-panel tbody tr');
  await page.screenshot({ path: shots + '/annuaire-mobile.png', fullPage: true });

  if (errors.length) throw new Error('Erreurs dans la console du navigateur : ' + errors.join(' | '));
  await browser.close();
})().catch((e) => { console.error(e); process.exit(1); });
