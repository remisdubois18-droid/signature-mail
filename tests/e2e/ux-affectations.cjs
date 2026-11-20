// Parcours « Affectations » (chantier UX 2-C, simplifié par le chantier S2) dans Chromium (Playwright requis).
// Usage : node tests/e2e/ux-affectations.cjs http://127.0.0.1:5092/ <dossier captures>
// Données fictives : groupe Conservatoire (45 personnes : 42 professeurs, une boîte partagée, une personne désactivée,
// une directrice servie par l'affectation prioritaire « Direction »), modèle « Portes ouvertes ».
// Une personne de la communication affecte « Portes ouvertes » au Conservatoire pour deux semaines, exclut la boîte
// partagée, comprend l'écart 45 → 42, vérifie trois dates, enregistre (saisie conservée après une erreur), change la
// priorité en voyant qui change de signature, puis vérifie les bénéficiaires dans « Qui reçoit quoi ».
// Simplification (docs/chantiers/simple-affectations.md) : en-tête court + aide repliée, poignées seulement en mode
// « Changer l'ordre », vérification résumée (listes de noms repliées), Qui reçoit quoi en deux colonnes avec « Filtres ».
const { chromium } = require('playwright');

const fail = (message) => { throw new Error(message); };
const iso = (d) => d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
const plusDays = (d, n) => new Date(d.getFullYear(), d.getMonth(), d.getDate() + n);

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  const call = async (method, path, body, csv) => {
    const r = await fetch(new URL(path, base), { method, headers: { 'Content-Type': csv ? 'text/csv' : 'application/json', 'X-SigMgr-Csrf': '1' }, body: csv ? body : body ? JSON.stringify(body) : undefined });
    const text = await r.text();
    if (!r.ok) fail(method + ' ' + path + ' : ' + r.status + ' ' + text);
    return text ? JSON.parse(text) : null;
  };

  // ---------- données fictives ----------
  const people = (extra = 0) => {
    const lines = ['email;nom affiché;fonction;service;groupes;type;actif',
      'alice.martin@exemple.fr;Alice Martin;Chargée de communication;Communication;Communication,Siège;;oui',
      'bruno.leroy@exemple.fr;Bruno Leroy;Commercial;Ventes;Ventes;;oui',
      'contact@exemple.fr;Exemple SA — Contact;;Accueil;Boîtes partagées;partagée;oui',
      'noreply@exemple.fr;Notifications automatiques;;;Comptes techniques;technique;oui'];
    for (let i = 1; i <= 42; i++) lines.push('prof' + String(i).padStart(2, '0') + '@conservatoire.example;Professeur ' + String(i).padStart(2, '0') + ';Professeur;Conservatoire;Conservatoire;;oui');
    lines.push('accueil@conservatoire.example;Accueil du conservatoire;;Conservatoire;Conservatoire;partagée;oui');
    lines.push('ancien.prof@conservatoire.example;Ancien professeur;Professeur;Conservatoire;Conservatoire;;non');
    lines.push('camille.directrice@conservatoire.example;Camille Directrice;Directrice;Conservatoire;Conservatoire,Direction;;oui');
    for (let i = 1; i <= extra; i++) lines.push('agent' + i + '@ville.example;Agent ' + String(i).padStart(4, '0') + ';Agent;Service ' + (i % 40) + ';Mairie,Service ' + (i % 40) + ';;oui');
    return lines.join('\n');
  };
  await call('POST', '/api/directory/import', people(), true);
  const created = await call('POST', '/api/templates', { name: 'Portes ouvertes', copyFrom: 'classique' });
  const template = await call('GET', '/api/templates/' + created.id);
  template.blocks.splice(0, 0, { type: 'text', text: 'Portes ouvertes du Conservatoire : venez nous rencontrer !' });
  await call('PUT', '/api/templates/' + created.id, template);
  const seeded = (await call('GET', '/api/rules')).rules;
  seeded.unshift({ id: 'direction', name: 'Direction', priority: 1, enabled: true, target: { kind: 'Group', value: 'Direction' }, exclusions: [], action: 'ApplyTemplate', templateId: 'classique', lock: 'Enforced' });
  seeded.forEach((r, i) => { r.priority = (i + 1) * 10; });
  await call('PUT', '/api/rules', seeded);

  const today = new Date();
  const from = iso(plusDays(today, 20));
  const until = iso(plusDays(today, 33)); // deux semaines, dates incluses

  const browser = await chromium.launch();
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 } });
  const page = await context.newPage();
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error' && !m.text().includes('500')) errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(e.message));
  const names = () => page.$$eval('#assign-list .assign-row', (rows) => rows.map((r) => r.querySelector('.assign-name').textContent));

  // ---------- liste lisible au repos ----------
  await page.goto(base + '#/rules');
  await page.waitForSelector('#assign-list .assign-row:has-text("Le groupe Direction reçoit Signature classique.")');
  await page.waitForSelector('#assign-list .assign-row:has-text("Le groupe Comptes techniques ne reçoit aucune signature.")');
  if (await page.locator('#assign-list input[type="text"], #assign-list select').count()) fail('La liste au repos ne doit contenir aucun champ modifiable');
  // Au repos : ni poignée ni flèches (mode « Changer l'ordre »), l'explication de la priorité est repliée derrière « ? ».
  if (await page.locator('#assign-list .drag-handle, #assign-list .move').count()) fail('Poignées et flèches seulement en mode « Changer l\'ordre »');
  if (await page.isVisible('.help-box')) fail('L\'aide doit être repliée');
  await page.click('.page-head .help-toggle');
  await page.waitForSelector('.help-box >> text=la première qui la concerne');
  await page.click('.page-head .help-toggle');
  if (await page.locator('#view a.btn-link.primary, #view button.primary').count() !== 1) fail('Une seule action principale attendue sur la liste');

  // ---------- depuis un modèle : nouvelle affectation avec le modèle présélectionné ----------
  await page.goto(base + '#/rules?nouvelle=1&modele=' + encodeURIComponent(created.id));
  await page.waitForSelector('h1:has-text("Nouvelle affectation")');
  if (!(await page.isChecked('input[name="rule-signature"][value="t:' + created.id + '"]'))) fail('Le modèle doit être présélectionné');
  // Population au clavier : groupe, recherche, flèche bas, Entrée.
  await page.focus('#target-Group');
  await page.keyboard.press('Space');
  await page.focus('#target-search');
  await page.keyboard.type('conserv');
  await page.waitForSelector('#target-search-liste:not([hidden]) >> text=Conservatoire');
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('Enter');
  await page.waitForSelector('#target-selected >> text=Groupe Conservatoire');
  await page.waitForSelector('#target-selected >> text=1 désactivée');
  // Période de deux semaines.
  await page.click('#period-period');
  await page.fill('#rule-from', from);
  await page.fill('#rule-until', until);
  // Phrase lisible mise à jour.
  await page.waitForSelector('#rule-sentence >> text=Le groupe Conservatoire reçoit Portes ouvertes');
  await page.waitForSelector('#rule-sentence >> text=inclus');
  // Écart 45 → 43 avant l'exception (directrice prioritaire, ancien professeur désactivé).
  await page.waitForSelector('#check-population >> text=45 personnes');
  await page.waitForFunction(() => document.querySelector('#check-applied strong') && document.querySelector('#check-applied strong').textContent === '43');
  // Exception : la boîte partagée du conservatoire (au clavier).
  await page.focus('#exclusion-search');
  await page.keyboard.type('accueil du');
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('Enter');
  await page.waitForSelector('#exclusion-list >> text=Accueil du conservatoire');
  await page.waitForFunction(() => document.querySelector('#check-applied strong') && document.querySelector('#check-applied strong').textContent === '42');
  const gap = await page.innerText('#check-gap');
  for (const expected of ['3 personnes ne la recevront pas', 'Accueil du conservatoire', 'exclu(e) par une exception (boîte partagée)', 'Camille Directrice', 'l\'affectation « Direction » est prioritaire', 'Ancien professeur', 'désactivé(e) dans l\'annuaire']) {
    if (!gap.includes(expected)) fail('Écart mal expliqué, attendu « ' + expected + ' » : ' + gap);
  }
  await page.waitForSelector('#rule-changes >> text=42 personnes changent de signature');
  // Liste nominative de « ce qui change » repliée (le nombre suffit au premier coup d'œil).
  if (await page.isVisible('#rule-changes .changes-list')) fail('La liste de « ce qui change » doit être repliée');
  if (!(await page.innerText('details.advanced summary')).includes('priorité')) fail('Réglages avancés : la priorité doit être résumée');
  if ((await page.inputValue('#rule-name')) !== 'Portes ouvertes — Conservatoire') fail('Nom proposé inattendu : ' + (await page.inputValue('#rule-name')));
  await page.screenshot({ path: shots + '/ux-affectations-formulaire.png', fullPage: true });

  // ---------- campagne : trois dates en un clic ----------
  await page.click('#check-dates');
  await page.waitForSelector('#timeline-days');
  const days = await page.$$eval('#timeline-days > li', (items) => items.map((li) => li.innerText));
  if (days.length !== 3) fail('Trois dates attendues : ' + days.length);
  if (!days[0].includes('Veille du début') || !days[0].includes('44 × Signature classique')) fail('Veille : ' + days[0]);
  if (!days[1].includes('Premier jour') || !days[1].includes('42 × Portes ouvertes')) fail('Premier jour : ' + days[1]);
  if (!days[2].includes('Lendemain de la fin') || !days[2].includes('44 × Signature classique')) fail('Lendemain : ' + days[2]);
  await page.waitForSelector('#timeline-verdict.ok-box >> text=la signature habituelle revient toute seule');
  await page.click('.timeline-detail summary');
  await page.waitForSelector('.timeline-table td.campaign');
  await page.locator('#step-when').screenshot({ path: shots + '/ux-affectations-trois-dates.png' });

  // ---------- enregistrement : une erreur de la console ne fait rien perdre ----------
  let failOnce = true;
  await page.route('**/api/rules', async (route) => {
    if (route.request().method() === 'PUT' && failOnce) {
      failOnce = false;
      await route.fulfill({ status: 500, contentType: 'application/json', body: JSON.stringify({ message: 'la console est momentanément indisponible' }) });
      return;
    }
    await route.continue();
  });
  await page.click('#rule-save');
  await page.waitForSelector('#rule-form-error:not([hidden]) >> text=Votre saisie est conservée');
  if ((await page.inputValue('#rule-from')) !== from || (await page.inputValue('#rule-until')) !== until) fail('Dates perdues après l\'erreur');
  if (!(await page.isVisible('#exclusion-list >> text=Accueil du conservatoire'))) fail('Exception perdue après l\'erreur');
  if (!(await page.isVisible('#target-selected >> text=Groupe Conservatoire'))) fail('Population perdue après l\'erreur');
  await page.screenshot({ path: shots + '/ux-affectations-erreur-conservee.png' });
  await page.click('#rule-save');
  await page.waitForSelector('#assign-list .assign-row.recent');
  await page.unroute('**/api/rules');
  const row = page.locator('#assign-list .assign-row.recent');
  const sentence = await row.locator('.assign-sentence').innerText();
  if (!/^Le groupe Conservatoire reçoit Portes ouvertes du .+ inclus\.$/.test(sentence)) fail('Phrase inattendue : ' + sentence);
  await row.locator('.assign-who:has-text("42 bénéficiaires pendant la campagne")').waitFor();
  const meta = await row.locator('.assign-sub').innerText();
  if (!meta.includes('1 exception') || !meta.includes('À venir')) fail('Ligne de détail inattendue : ' + meta);
  // Le nom « Portes ouvertes — Conservatoire » répète la phrase : il reste dans la page (infobulle) sans être affiché.
  if ((await row.locator('.assign-name').textContent()) !== 'Portes ouvertes — Conservatoire' || await row.locator('.assign-name').isVisible()) fail('Nom en doublon de la phrase : masqué attendu');
  if ((await row.locator('.assign-rank').innerText()) !== '5') fail('Priorité 5 attendue');
  if (!(await row.innerText()).includes('À venir')) fail('État « À venir » attendu');
  await page.screenshot({ path: shots + '/ux-affectations-liste.png', fullPage: true });

  // ---------- priorité : qui change de signature avant de valider ----------
  // « Portes ouvertes » passe avant « Direction » (au clavier : poignée + flèches).
  const position = (await names()).indexOf('Portes ouvertes — Conservatoire');
  await page.click('#order-mode');
  await page.waitForSelector('#order-panel:not([hidden]) >> text=Faites glisser');
  await row.locator('.drag-handle').focus();
  for (let i = 0; i < position; i++) await page.keyboard.press('ArrowUp');
  await page.waitForFunction(() => document.querySelector('#assign-list .assign-row .assign-name').textContent === 'Portes ouvertes — Conservatoire');
  await page.waitForSelector('#order-panel:not([hidden]) >> text=1 personne changera de signature');
  const impact = await page.innerText('#order-panel');
  if (!impact.includes('Camille Directrice') || !impact.includes('« Signature classique »') || !impact.includes('« Portes ouvertes »')) fail('Bilan du changement de priorité : ' + impact);
  await page.screenshot({ path: shots + '/ux-affectations-priorite.png', fullPage: true });
  // Quitter sans valider : la console le signale.
  await page.click('.sidenav a[data-view="result"]');
  await page.waitForSelector('dialog[open] >> text=Le nouvel ordre des affectations n\'est pas enregistré');
  await page.click('dialog[open] button:has-text("Rester sur la page")');
  await page.click('#order-validate');
  await page.waitForSelector('#order-panel[hidden]', { state: 'attached' });
  const order = (await call('GET', '/api/rules')).rules.sort((a, b) => a.priority - b.priority).map((r) => r.name);
  if (order[0] !== 'Portes ouvertes — Conservatoire' || order[1] !== 'Direction') fail('Nouvel ordre non enregistré : ' + order);

  // Menu secondaire au clavier : Échap le referme.
  await page.locator('#assign-list .assign-row').first().locator('.more-menu summary').focus();
  await page.keyboard.press('Enter');
  await page.waitForSelector('.more-menu[open]');
  await page.keyboard.press('Escape');
  await page.waitForSelector('.more-menu[open]', { state: 'detached' });

  // ---------- bénéficiaires dans « Qui reçoit quoi » (date de la campagne), retour avec les filtres ----------
  await page.locator('#assign-list .assign-row').first().locator('.assign-who').click();
  await page.waitForSelector('#result-count');
  if (!page.url().includes('date=' + from)) fail('« Qui reçoit quoi » doit s\'ouvrir au premier jour de la campagne : ' + page.url());
  await page.waitForSelector('#result-count:has-text("43 adresse(s) sur")'); // 42 + la directrice, désormais servie par la campagne
  // Filtres actifs visibles en puces (panneau « Filtres » replié) ; tableau Personne / Signature.
  await page.waitForSelector('#result-active >> text=Portes ouvertes — Conservatoire');
  await page.waitForSelector('#result-active >> text=Date');
  if ((await page.locator('#view thead th').count()) !== 2) fail('Qui reçoit quoi : deux colonnes attendues');
  await page.fill('#result-search', 'prof0');
  await page.waitForSelector('#result-count:has-text("9 adresse(s) sur")');
  if (!page.url().includes('q=prof0')) fail('La recherche doit être dans l\'adresse : ' + page.url());
  await page.waitForSelector('#result-why summary');
  if (await page.getAttribute('#result-why', 'open') !== null) fail('« Pourquoi cette signature ? » doit être replié');
  await page.click('#result-why summary');
  await page.waitForSelector('#result-why >> text=grâce à l\'affectation « Portes ouvertes — Conservatoire »');
  await page.screenshot({ path: shots + '/ux-affectations-qui-recoit-quoi.png', fullPage: true });
  await page.click('#result-why a:has-text("Affectation « Portes ouvertes — Conservatoire »")');
  await page.waitForSelector('h1:has-text("Modifier « Portes ouvertes — Conservatoire »")');
  await page.click('#back-link a');
  await page.waitForSelector('#result-search');
  if ((await page.inputValue('#result-search')) !== 'prof0') fail('Le retour doit retrouver la recherche');

  // ---------- tablette : pas de débordement, vérification sous le formulaire ----------
  await page.setViewportSize({ width: 820, height: 1180 });
  for (const view of ['#/rules', '#/rules?regle=direction', '#/result']) {
    await page.goto(base + view);
    await page.waitForSelector('h1');
    await page.waitForTimeout(400);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    if (overflow > 2) fail('Débordement horizontal sur ' + view + ' (tablette) : ' + overflow + ' px');
  }
  await page.goto(base + '#/rules');
  await page.waitForSelector('#assign-list .assign-who');
  await page.screenshot({ path: shots + '/ux-affectations-liste-tablette.png', fullPage: true });
  await page.goto(base + '#/rules?nouvelle=1&modele=' + encodeURIComponent(created.id));
  await page.waitForSelector('#step-sig');
  await page.screenshot({ path: shots + '/ux-affectations-formulaire-tablette.png', fullPage: true });

  // ---------- annuaire volumineux : 3 000 personnes de plus ----------
  await page.setViewportSize({ width: 1440, height: 900 });
  await call('POST', '/api/directory/import', people(3000), true);
  let t0 = Date.now();
  await page.goto(base + '#/rules');
  await page.waitForFunction(() => [...document.querySelectorAll('#assign-list .assign-who')].length >= 4, null, { timeout: 15000 });
  const listTime = Date.now() - t0;
  t0 = Date.now();
  await page.goto(base + '#/rules?regle=direction');
  await page.waitForSelector('#check-applied', { timeout: 15000 });
  const formTime = Date.now() - t0;
  t0 = Date.now();
  await page.goto(base + '#/result');
  await page.waitForSelector('#result-more:not([hidden])', { timeout: 15000 });
  const resultTime = Date.now() - t0;
  if ((await page.locator('#view tbody tr').count()) > 200) fail('« Qui reçoit quoi » doit s\'afficher par paquets');
  if (listTime > 8000 || formTime > 8000 || resultTime > 8000) fail('Trop lent avec 3 000 personnes : liste ' + listTime + ' ms, formulaire ' + formTime + ' ms, qui reçoit quoi ' + resultTime + ' ms');
  console.log('Annuaire de 3 000 personnes : liste ' + listTime + ' ms, formulaire ' + formTime + ' ms, qui reçoit quoi ' + resultTime + ' ms');

  if (/\b(null|undefined|NaN)\b/.test(await page.innerText('#view'))) fail('Texte « null », « undefined » ou « NaN » affiché');
  if (errors.length) fail('Erreurs dans la console du navigateur : ' + errors.join(' | '));
  await browser.close();
  console.log('Parcours affectations : OK');
})().catch((e) => { console.error(e); process.exit(1); });
