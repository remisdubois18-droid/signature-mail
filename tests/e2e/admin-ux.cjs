// Parcours « administration » (chantier admin-ux) : coque, tableau de bord, paramètres, publication, composants, petit écran.
// Usage : node tests/e2e/admin-ux.cjs http://127.0.0.1:5092/ <dossier captures>  (console neuve, données de démonstration)
const { chromium } = require('playwright');

const assert = (condition, message) => { if (!condition) throw new Error(message); };

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1360, height: 900 } });
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(e.message));
  const status = async () => (await page.evaluate(async () => (await fetch('/api/status')).json()));

  // --- Tableau de bord : écran d'accueil par défaut ---
  await page.goto(base);
  await page.waitForSelector('h1:has-text("Tableau de bord")');
  await page.waitForSelector('#home-first-steps');
  assert(await page.getAttribute('.nav-item[data-view="home"]', 'aria-current') === 'page', 'Menu : tableau de bord non sélectionné');
  assert((await page.textContent('#status-line')).includes('Rien de publié'), 'En-tête : état « Rien de publié » attendu');
  assert((await page.textContent('#home-first-steps')).includes('0 sur 6'), 'Premiers pas : 0 sur 6 attendu');
  // Trois questions : à publier, dernière diffusion, à traiter.
  for (const id of ['#home-pending', '#home-last', '#home-alerts']) assert(await page.isVisible(id), 'Tableau de bord : ' + id + ' attendu');
  assert((await page.textContent('#home-pending')).includes('Rien n\'est encore publié'), 'À publier : « Rien n\'est encore publié » attendu');
  assert((await page.textContent('#home-last')).includes('Aucune version publiée'), 'Dernière diffusion : « Aucune version publiée » attendu');
  await page.screenshot({ path: shots + '/admin-tableau-de-bord.png', fullPage: true });

  // --- Fil d'Ariane et titre ---
  // Le menu indique l'écran : fil d'Ariane seulement pour un élément ouvert (« Modèles de signature › Signature classique »).
  await page.click('.nav-item[data-view="templates"]');
  await page.waitForSelector('.nav-item[data-view="templates"][aria-current="page"]');
  assert(await page.isHidden('#breadcrumb'), 'Fil d\'Ariane inutile sur une liste');
  await page.goto(base + '#/templates/classique');
  await page.waitForSelector('.block-card');
  await page.waitForSelector('#breadcrumb [aria-current="page"]:has-text("Signature classique")');
  assert((await page.textContent('#breadcrumb')).includes('Modèles de signature'), 'Fil d\'Ariane : retour aux modèles absent');
  assert((await page.title()).startsWith('Modèles'), 'Titre de l\'onglet inattendu : ' + await page.title());

  // --- Paramètres : enregistrement, garde « non enregistré », accessibilité des champs ---
  await page.goto(base + '#/settings');
  await page.waitForSelector('#settings-organisation');
  const unlabelled = await page.$$eval('main input, main select', (els) => els.filter((e) => !e.labels || e.labels.length === 0).length);
  assert(unlabelled === 0, unlabelled + ' champ(s) des paramètres sans libellé');
  assert(await page.isDisabled('#settings-save'), 'Enregistrer devrait être désactivé sans modification');
  await page.fill('#settings-organisation input', 'Exemple SA');
  await page.waitForSelector('text=Modifications non enregistrées');
  await page.click('.nav-item[data-view="rules"]');
  await page.waitForSelector('dialog[open]:has-text("Modifications non enregistrées")');
  assert(await page.isVisible('dialog[open] button:has-text("Enregistrer et continuer")'), 'La garde doit proposer d\'enregistrer');
  await page.click('dialog[open] button:has-text("Rester sur la page")');
  await page.waitForSelector('dialog[open]', { state: 'detached' });
  assert(page.url().endsWith('#/settings'), 'La garde aurait dû rester sur les paramètres : ' + page.url());
  await page.fill('input[data-default="telephone"]', '+33 1 99 88 77 66');
  await page.fill('input[data-default="website"]', 'www.exemple.fr');
  await page.selectOption('#settings-timezone', 'Europe/Paris');
  await page.screenshot({ path: shots + '/admin-parametres.png', fullPage: true });
  await page.click('#settings-save');
  await page.waitForSelector('text=Paramètres enregistrés.');
  await page.waitForFunction(() => document.getElementById('org-name').textContent === 'Exemple SA');
  const saved = await page.evaluate(async () => (await fetch('/api/settings')).json());
  assert(saved.settings.defaults.telephone === '+33 1 99 88 77 66' && saved.settings.timeZone === 'Europe/Paris', 'Paramètres non enregistrés');
  const bruno = await page.evaluate(async () => (await fetch('/api/signature?address=bruno.leroy%40exemple.fr')).json());
  assert(bruno.html.includes('+33 1 99 88 77 66'), 'Téléphone par défaut absent de la signature de Bruno');

  // --- Publication : confirmation, annulation, puis publication ---
  await page.goto(base + '#/home');
  await page.waitForSelector('#home-first-steps');
  await page.click('#publish-button');
  await page.waitForSelector('dialog[open]:has-text("Vérifier avant la première publication")');
  await page.waitForTimeout(300); // fin de l'animation d'ouverture
  await page.screenshot({ path: shots + '/admin-confirmation-publication.png' });
  await page.click('dialog[open] button:has-text("Annuler")');
  await page.waitForSelector('dialog[open]', { state: 'detached' });
  assert((await status()).lastPublishedVersion === 0, 'Annuler ne doit pas publier');
  await page.click('[data-publish]');
  await page.click('#review-publish');
  await page.waitForSelector('#publication-summary >> text=Version 1 publiée');
  await page.waitForFunction(() => location.hash === '#/publications/1');
  await page.waitForFunction(() => document.getElementById('status-line').textContent === 'Tout est publié');
  assert(await page.isHidden('#unpublished-banner'), 'Bandeau visible alors que tout est publié');

  // --- Modification après publication : bandeau et état « non publié » ---
  await page.evaluate(async () => {
    const rules = (await (await fetch('/api/rules')).json()).rules;
    rules[0].name = rules[0].name + ' (modifiée)';
    await fetch('/api/rules', { method: 'PUT', headers: { 'Content-Type': 'application/json', 'X-SigMgr-Csrf': '1' }, body: JSON.stringify(rules) });
  });
  // Un seul rappel : la pastille de l'en-tête (cliquable : ouvre le bilan), plus de bandeau répété sur chaque écran.
  await page.goto(base + '#/rules');
  await page.waitForFunction(() => document.getElementById('status-line').textContent === 'Modifications non publiées');
  assert(await page.isHidden('#unpublished-banner'), 'Bandeau jaune encore affiché');
  await page.click('#publish-state');
  await page.waitForSelector('.review-dialog');
  await page.click('.review-dialog button:has-text("Annuler")');
  await page.goto(base + '#/home');
  await page.waitForSelector('#home-pending');
  assert((await page.textContent('#status-line')) === 'Modifications non publiées', 'En-tête : état « non publié » attendu');
  assert((await page.textContent('#home-pending')).includes('Modifications en attente : 1 affectation modifiée'), 'Tableau de bord : « À publier » incorrect');
  assert((await page.textContent('#home-last')).includes('Version 1'), 'Tableau de bord : dernière diffusion absente');
  await page.screenshot({ path: shots + '/admin-modifications-non-publiees.png', fullPage: true });

  // --- Composants du système de design (utilisables par tous les écrans) ---
  const components = await page.evaluate(async () => {
    const m = await import('/assets/core.js');
    const out = {};
    const host = document.createElement('div');
    document.getElementById('view').append(host);
    const table = m.dataTable({
      columns: [{ key: 'name', label: 'Nom' }, { key: 'age', label: 'Âge' }],
      rows: [{ name: 'Émile', age: 30 }, { name: 'zoé', age: 4 }, { name: 'Anne', age: 12 }],
    });
    host.append(table);
    const names = () => [...table.querySelectorAll('tbody tr td:first-child')].map((td) => td.textContent);
    table.querySelectorAll('th button')[1].click();
    out.sortedByAge = names().join(',');
    table.querySelectorAll('th button')[0].click();
    table.querySelectorAll('th button')[0].click();
    out.sortedByNameDesc = names().join(',');
    out.ariaSort = table.querySelectorAll('th')[0].getAttribute('aria-sort');
    const search = table.querySelector('input[type="search"]');
    search.value = 'emile'; search.dispatchEvent(new Event('input'));
    out.search = names().join(',') + '|' + table.querySelector('.table-count').textContent;
    search.value = 'xyz'; search.dispatchEvent(new Event('input'));
    out.noMatch = table.querySelector('.table-empty').textContent;
    host.remove();

    const pending = m.promptDialog({ title: 'Renommer', label: 'Nouveau nom', value: 'Ancien' });
    const dlg = document.querySelector('dialog[open]');
    out.promptFocus = document.activeElement && document.activeElement.value;
    dlg.querySelector('input').value = 'Nouveau';
    [...dlg.querySelectorAll('button')].find((b) => b.textContent === 'Valider').click();
    out.prompt = await pending;

    const confirmed = m.confirmDialog({ title: 'Supprimer ?', message: 'Action définitive.', confirmLabel: 'Supprimer', danger: true });
    out.dangerFocus = document.activeElement && document.activeElement.textContent;
    document.querySelector('dialog[open]').dispatchEvent(new Event('cancel'));
    document.querySelector('dialog[open]').close('');
    out.confirm = await confirmed;

    const panel = m.sidePanel({ title: 'Fiche', body: [m.field({ label: 'Nom', control: Object.assign(document.createElement('input'), { type: 'text' }) })] });
    out.panelOpen = panel.element.open && Boolean(panel.element.querySelector('label[for]'));
    panel.close();
    await new Promise((r) => setTimeout(r, 50)); // l'événement « close » est asynchrone
    out.panelRemoved = !panel.element.isConnected;
    m.notify('Notification de test', { kind: 'warning' });
    out.notification = document.querySelector('.notification.warning p').textContent;
    return out;
  });
  assert(components.sortedByAge === 'zoé,Anne,Émile', 'Tri numérique : ' + components.sortedByAge);
  assert(components.sortedByNameDesc === 'zoé,Émile,Anne', 'Tri alphabétique décroissant : ' + components.sortedByNameDesc);
  assert(components.ariaSort === 'descending', 'aria-sort attendu : descending');
  assert(components.search === 'Émile|1 sur 3', 'Recherche sans accents : ' + components.search);
  assert(components.noMatch.includes('Aucun résultat'), 'État vide de recherche absent');
  assert(components.promptFocus === 'Ancien' && components.prompt === 'Nouveau', 'Fenêtre de saisie : ' + JSON.stringify(components));
  assert(components.dangerFocus === 'Annuler' && components.confirm === false, 'Confirmation dangereuse : le focus doit être sur Annuler');
  assert(components.panelOpen && components.panelRemoved, 'Panneau latéral');
  assert(components.notification === 'Notification de test', 'Notification');

  // --- Publication : la revue d'impact est toujours affichée ---
  await page.click('#publish-button');
  await page.waitForSelector('.review-dialog');
  await page.click('#review-publish');
  await page.waitForSelector('#publication-summary >> text=Version 2 publiée');

  // --- Tableau de bord après publication et étapes faites ---
  await page.goto(base + '#/home');
  // Après la première publication, le guide « Premiers pas » laisse la place aux trois questions.
  await page.waitForSelector('#home-pending');
  assert(await page.isHidden('#home-first-steps'), 'Premiers pas encore affichés après publication');

  // --- Petit écran : menu repliable, accessible au clavier ---
  const phone = await browser.newPage({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true });
  phone.on('pageerror', (e) => errors.push('mobile : ' + e.message));
  await phone.goto(base + '#/home');
  await phone.waitForSelector('#home-pending');
  assert(await phone.isHidden('#sidebar') || !(await phone.locator('#sidebar').isVisible()), 'Menu visible d\'emblée sur téléphone');
  const overflow = await phone.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
  assert(overflow <= 0, 'Défilement horizontal sur téléphone : ' + overflow + ' px');
  await phone.screenshot({ path: shots + '/admin-telephone-accueil.png', fullPage: true });
  await phone.click('#menu-button');
  await phone.waitForSelector('#sidebar', { state: 'visible' });
  await phone.waitForTimeout(300);
  assert(await phone.getAttribute('#menu-button', 'aria-expanded') === 'true', 'aria-expanded du menu');
  await phone.screenshot({ path: shots + '/admin-telephone-menu.png' });
  await phone.keyboard.press('Escape');
  await phone.waitForSelector('#sidebar', { state: 'hidden' });
  await phone.click('#menu-button');
  await phone.click('.nav-item[data-view="directory"]');
  await phone.waitForFunction(() => location.hash === '#/directory' && !document.body.classList.contains('sidebar-open'));
  await phone.goto(base + '#/settings');
  await phone.waitForSelector('#settings-organisation');
  const settingsOverflow = await phone.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
  assert(settingsOverflow <= 0, 'Paramètres : défilement horizontal sur téléphone : ' + settingsOverflow + ' px');
  await phone.screenshot({ path: shots + '/admin-telephone-parametres.png', fullPage: true });

  await browser.close();
  if (errors.length) throw new Error('Erreurs console : ' + errors.join(' | '));
  console.log('Parcours administration : OK');
})().catch((e) => { console.error(e); process.exit(1); });
