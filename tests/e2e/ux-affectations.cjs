// Parcours « Destinataires et périodes » (chantier R2 de la refonte ; avant : « Affectations », chantiers UX 2-C et S2)
// dans Chromium (Playwright requis). Usage : node tests/e2e/ux-affectations.cjs http://127.0.0.1:5092/ <dossier captures>
// Données fictives : groupe Conservatoire (45 personnes : 42 professeurs, une boîte partagée, une personne désactivée,
// une directrice servie par la ligne « Direction », placée plus haut), signature « Portes ouvertes », bannière « Noël ».
// Une personne de la communication choisit « Portes ouvertes » pour le Conservatoire pendant deux semaines, exclut la
// boîte partagée, comprend l'écart 45 → 42, voit avant / pendant / après, enregistre POUR PLUS TARD (saisie conservée
// après une erreur ; le brouillon n'est pas envoyé même quand un collègue envoie), le reprend depuis la liste sans
// doublon, l'enregistre (prête à envoyer, rien n'est envoyé tout seul), change l'ordre (révision : un collègue a modifié
// entre-temps → liste actualisée), ouvre la fiche de la campagne (avant / pendant / après, dates, arrêter, reprendre,
// dupliquer), puis vérifie la signature de chacun (bannières comprises).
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
  // Bannière « Noël » (prête) et brouillon de bannière « Vœux » (préparés dans l'assistant de l'accueil).
  const bannerTemplate = (name, text) => ({ name, placement: 'AppendToPersonal', blocks: [{ type: 'text', text, bold: true }] });
  const noel = (await call('POST', '/api/ajouts', { rule: { name: 'Noël', enabled: true, target: { kind: 'All' }, exclusions: [], action: 'ApplyTemplate', lock: 'Enforced', validFrom: from, validUntil: until }, template: bannerTemplate('Noël', 'Joyeuses fêtes !') })).rule;
  const voeux = (await call('POST', '/api/ajouts', { rule: { name: 'Vœux', draft: true, enabled: true, target: { kind: 'All' }, exclusions: [], action: 'ApplyTemplate', lock: 'Enforced', validFrom: iso(plusDays(today, 40)), validUntil: iso(plusDays(today, 60)) }, template: bannerTemplate('Vœux', 'Meilleurs vœux') })).rule;

  const browser = await chromium.launch();
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'fr-FR' });
  const page = await context.newPage();
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error' && !m.text().includes('500') && !m.text().includes('409')) errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(e.message));
  const names = () => page.$$eval('#assign-list .assign-row', (rows) => rows.map((r) => r.querySelector('.assign-name').textContent));
  const appliedIs = (n) => page.waitForFunction((v) => document.querySelector('#check-applied strong') && document.querySelector('#check-applied strong').textContent === v, String(n), { timeout: 10000 });

  // ---------- liste au repos : trois rubriques, une phrase par ligne ----------
  await page.goto(base + '#/rules');
  await page.waitForSelector('h1:has-text("Destinataires et périodes")');
  await page.waitForSelector('#assign-list .assign-row:has-text("Le groupe Direction reçoit la signature « Signature classique ».")');
  await page.waitForSelector('#assign-list .assign-row:has-text("Le groupe Comptes techniques ne reçoit aucune signature.")');
  await page.waitForSelector('#banner-list .assign-row:has-text("La bannière « Noël » est ajoutée sous la signature de tout le personnel")');
  await page.waitForSelector('#draft-list .assign-row:has-text("La bannière « Vœux »")');
  // Un brouillon de bannière se reprend dans l'assistant de l'accueil (même brouillon : pas de doublon).
  if ((await page.getAttribute('#draft-list .assign-row:has-text("Vœux") a:has-text("Reprendre")', 'href')) !== '#/banniere/' + voeux.id) fail('Le brouillon de bannière doit se reprendre dans l\'assistant');
  if (!(await page.innerText('#draft-list')).includes('Préparé aujourd\'hui')) fail('Auteur et heure du brouillon attendus');
  if (await page.locator('#view .assign-list input[type="text"], #view .assign-list select').count()) fail('La liste au repos ne doit contenir aucun champ modifiable');
  if (await page.locator('#assign-list .drag-handle, #assign-list .move').count()) fail('Poignées et flèches seulement en mode « Changer l\'ordre »');
  if (await page.isVisible('.help-box')) fail('L\'aide doit être repliée');
  await page.click('.page-head .help-toggle');
  await page.waitForSelector('.help-box >> text=la première ligne qui la concerne');
  await page.click('.page-head .help-toggle');
  if (await page.locator('#view a.btn-link.primary, #view button.primary').count() !== 1) fail('Une seule action principale attendue sur la liste');
  for (const word of ['affectation', 'Affectation', 'modèle', 'publication', 'bénéficiaire']) if ((await page.innerText('#view')).includes(word)) fail('Mot à ne plus écrire : ' + word);
  await page.screenshot({ path: shots + '/ux-affectations-liste-repos.png', fullPage: true });

  // ---------- depuis une signature : formulaire avec la signature présélectionnée ----------
  await page.goto(base + '#/rules?nouvelle=1&modele=' + encodeURIComponent(created.id));
  await page.waitForSelector('h1:has-text("Choisir qui reçoit une signature")');
  if (!(await page.isChecked('input[name="rule-signature"][value="t:' + created.id + '"]'))) fail('La signature doit être présélectionnée');
  if (await page.locator('input[name="rule-signature"][value="t:' + noel.templateId + '"]').count()) fail('Une bannière ne doit pas être proposée comme signature');
  if (!(await page.isChecked('#target-groups'))) fail('« Un ou plusieurs groupes » attendu par défaut');
  // Destinataires au clavier : recherche, Entrée.
  await page.focus('#target-search');
  await page.keyboard.type('conserv');
  await page.waitForSelector('#target-search-list:not([hidden]) >> text=Groupe Conservatoire');
  await page.keyboard.press('Enter');
  await page.waitForSelector('#audience-box ul.uc-chips >> text=Groupe Conservatoire');
  // Période de deux semaines.
  await page.click('#rule-period');
  await page.fill('#rule-from', from);
  await page.fill('#rule-until', until);
  await page.waitForSelector('#rule-summary >> text=inclus');
  await page.waitForSelector('#rule-sentence >> text=Le groupe Conservatoire reçoit la signature « Portes ouvertes »');
  await page.waitForSelector('#rule-sentence >> text=inclus');
  // Écart 45 → 43 avant l'exception (directrice couverte par « Direction », plus haut ; ancien professeur désactivé).
  await page.waitForSelector('#check-population >> text=45 personnes');
  await appliedIs(43);
  // Exception : la boîte partagée du conservatoire (au clavier).
  await page.click('#target-exceptions > summary');
  await page.focus('#target-except');
  await page.keyboard.type('accueil du');
  await page.waitForSelector('#target-except-list:not([hidden]) >> text=Accueil du conservatoire');
  await page.keyboard.press('Enter');
  await page.waitForSelector('#audience-box ul.uc-chips[aria-label="Exceptions"] >> text=Accueil du conservatoire');
  await appliedIs(42);
  const gap = await page.innerText('#check-gap');
  for (const expected of ['3 personnes ne la recevront pas', 'Accueil du conservatoire', 'exclu(e) par une exception (boîte partagée)', 'Camille Directrice', 'la ligne « Direction », plus haut dans la liste, décide pour elle', 'Ancien professeur', 'désactivé(e) dans Personnes et services']) {
    if (!gap.includes(expected)) fail('Écart mal expliqué, attendu « ' + expected + ' » : ' + gap);
  }
  await page.waitForSelector('#rule-changes >> text=42 personnes changent de signature');
  if (await page.isVisible('#rule-changes .changes-list')) fail('La liste de « ce qui change » doit être repliée');
  await page.waitForSelector('#rule-preview iframe');
  if (!(await page.innerText('details.advanced summary')).includes('de la liste')) fail('Plus d\'options : la place dans la liste doit être résumée');
  if ((await page.inputValue('#rule-name')) !== 'Portes ouvertes — Conservatoire') fail('Nom proposé inattendu : ' + (await page.inputValue('#rule-name')));
  await page.screenshot({ path: shots + '/ux-affectations-formulaire.png', fullPage: true });

  // ---------- avant, pendant, après en un clic ----------
  await page.click('#check-dates');
  await page.waitForSelector('#timeline-days');
  const days = await page.$$eval('#timeline-days > li', (items) => items.map((li) => li.innerText));
  if (days.length !== 3) fail('Trois dates attendues : ' + days.length);
  if (!days[0].includes('Avant') || !days[0].includes('44 × Signature classique')) fail('Avant : ' + days[0]);
  if (!days[1].includes('Pendant') || !days[1].includes('42 × Portes ouvertes')) fail('Pendant : ' + days[1]);
  if (!days[2].includes('Après') || !days[2].includes('44 × Signature classique')) fail('Après : ' + days[2]);
  await page.waitForSelector('#timeline-verdict.ok-box >> text=chacun retrouve sa signature d\'avant');
  await page.click('.timeline-detail summary');
  await page.waitForSelector('.timeline-table td.campaign');
  await page.locator('#step-when').screenshot({ path: shots + '/ux-affectations-trois-dates.png' });

  // ---------- « Enregistrer pour plus tard » : une erreur de la console ne fait rien perdre ----------
  let failOnce = true;
  await page.route('**/api/rules/*', async (route) => {
    if (route.request().method() === 'PUT' && failOnce) {
      failOnce = false;
      await route.fulfill({ status: 500, contentType: 'application/json', body: JSON.stringify({ message: 'la console est momentanément indisponible' }) });
      return;
    }
    await route.continue();
  });
  await page.click('#rule-save-draft');
  await page.waitForSelector('#rule-form-error:not([hidden]) >> text=Votre saisie est conservée');
  if ((await page.inputValue('#rule-from')) !== from || (await page.inputValue('#rule-until')) !== until) fail('Dates perdues après l\'erreur');
  if (!(await page.isVisible('#audience-box ul.uc-chips[aria-label="Exceptions"] >> text=Accueil du conservatoire'))) fail('Exception perdue après l\'erreur');
  if (!(await page.isVisible('#audience-box ul.uc-chips >> text=Groupe Conservatoire'))) fail('Destinataires perdus après l\'erreur');
  await page.screenshot({ path: shots + '/ux-affectations-erreur-conservee.png' });
  await page.click('#rule-save-draft');
  await page.waitForSelector('#rules-done >> text=Brouillon enregistré');
  await page.waitForSelector('#rules-done >> text=Rien n\'est envoyé aux PC');
  await page.unroute('**/api/rules/*');
  await page.waitForSelector('#draft-list .assign-row.recent:has-text("Le groupe Conservatoire")');
  let rules = await call('GET', '/api/rules');
  const draft = rules.rules.find((r) => r.name === 'Portes ouvertes — Conservatoire');
  if (!draft || draft.draft !== true || rules.states[draft.id] !== 'draft') fail('Brouillon attendu (draft) : ' + JSON.stringify(draft));
  await page.screenshot({ path: shots + '/ux-affectations-brouillon-enregistre.png', fullPage: true });
  // Un collègue envoie ses propres changements : le brouillon ne part pas.
  const review = await call('GET', '/api/publications/review');
  await call('POST', '/api/publish', { reviewToken: review.token });
  rules = await call('GET', '/api/rules');
  if (rules.states[draft.id] !== 'draft' || !rules.rules.find((r) => r.id === draft.id).draft) fail('Le brouillon ne doit pas partir avec l\'envoi d\'un collègue');

  // ---------- reprendre le brouillon depuis la liste, puis « Enregistrer » (prête à envoyer) : pas de doublon ----------
  await page.goto(base + '#/rules');
  await page.click('#draft-list .assign-row:has-text("Le groupe Conservatoire") a:has-text("Reprendre")');
  await page.waitForSelector('h1:has-text("Reprendre le brouillon « Portes ouvertes — Conservatoire »")');
  if ((await page.inputValue('#rule-from')) !== from || (await page.inputValue('#rule-until')) !== until) fail('Dates du brouillon perdues');
  await page.waitForSelector('#audience-box ul.uc-chips[aria-label="Exceptions"] >> text=Accueil du conservatoire');
  await appliedIs(42);
  await page.click('#rule-save');
  await page.waitForSelector('#rules-done >> text=Enregistrée, prête à envoyer');
  await page.waitForSelector('#assign-list .assign-row.recent');
  rules = await call('GET', '/api/rules');
  if (rules.rules.filter((r) => r.name === 'Portes ouvertes — Conservatoire').length !== 1) fail('Doublon après reprise du brouillon');
  if (rules.rules.find((r) => r.id === draft.id).draft || rules.states[draft.id] !== 'new') fail('Prête à envoyer attendue, jamais envoyée toute seule : ' + rules.states[draft.id]);
  if (await page.locator('#draft-list .assign-row:has-text("Le groupe Conservatoire")').count()) fail('Le brouillon repris ne doit plus être dans « Brouillons »');
  const row = page.locator('#assign-list .assign-row.recent');
  const sentence = await row.locator('.assign-sentence').innerText();
  if (!/^Le groupe Conservatoire, sauf Accueil du conservatoire, reçoit la signature « Portes ouvertes » du .+ inclus\.$/.test(sentence)) fail('Phrase inattendue : ' + sentence);
  await row.locator('.assign-who:has-text("42 personnes pendant la campagne")').waitFor();
  const meta = await row.locator('.assign-sub').innerText();
  if (!meta.includes('1 exception') || !meta.includes('Prête à envoyer')) fail('Ligne de détail inattendue : ' + meta);
  if ((await row.locator('.assign-name').textContent()) !== 'Portes ouvertes — Conservatoire' || await row.locator('.assign-name').isVisible()) fail('Nom en doublon de la phrase : masqué attendu');
  if ((await row.locator('.assign-rank').innerText()) !== '5') fail('5e place attendue');
  // L'envoi est proposé, jamais déclenché : le bouton ouvre le bilan, qu'on referme.
  await page.click('#rules-done-send');
  await page.waitForSelector('.review-dialog');
  await page.click('.review-dialog button:has-text("Annuler")');
  if ((await call('GET', '/api/rules')).states[draft.id] !== 'new') fail('Rien ne doit partir sans confirmation');
  await page.screenshot({ path: shots + '/ux-affectations-liste.png', fullPage: true });

  // ---------- ordre : qui change de signature avant d'enregistrer ; un collègue a modifié entre-temps ----------
  const moveUp = async () => {
    const position = (await names()).indexOf('Portes ouvertes — Conservatoire');
    await page.click('#order-mode');
    await page.waitForSelector('#order-panel:not([hidden]) >> text=Faites glisser');
    await page.locator('#assign-list .assign-row:has-text("Portes ouvertes") .drag-handle').focus();
    for (let i = 0; i < position; i++) await page.keyboard.press('ArrowUp');
    await page.waitForFunction(() => document.querySelector('#assign-list .assign-row .assign-name').textContent === 'Portes ouvertes — Conservatoire');
    await page.waitForSelector('#order-panel:not([hidden]) >> text=1 personne changera de signature');
  };
  await moveUp();
  const impact = await page.innerText('#order-panel');
  if (!impact.includes('Camille Directrice') || !impact.includes('« Signature classique »') || !impact.includes('« Portes ouvertes »')) fail('Bilan du changement d\'ordre : ' + impact);
  await page.screenshot({ path: shots + '/ux-affectations-priorite.png', fullPage: true });
  // Quitter sans enregistrer : la console le signale.
  await page.click('.sidenav a[data-view="templates"]');
  await page.waitForSelector('dialog[open] >> text=Le nouvel ordre de la liste « Signature de chacun » n\'est pas enregistré');
  await page.click('dialog[open] button:has-text("Rester sur la page")');
  // Un collègue enregistre une autre ligne entre-temps : l'ordre est refusé, la liste actualisée, rien n'est écrasé.
  const ventes = (await call('GET', '/api/rules')).rules.find((r) => r.id === 'ventes');
  await call('PUT', '/api/rules/ventes', { ...ventes, name: 'Équipe commerciale (par un collègue)' });
  await page.click('#order-validate');
  await page.waitForSelector('.notification >> text=Un collègue a modifié la liste entre-temps');
  await page.waitForSelector('#assign-list .assign-row:has-text("Équipe commerciale (par un collègue)")', { state: 'attached' });
  if ((await names())[0] === 'Portes ouvertes — Conservatoire') fail('Le nouvel ordre ne doit pas être enregistré après un conflit');
  await moveUp();
  await page.click('#order-validate');
  await page.waitForSelector('#order-panel[hidden]', { state: 'attached' });
  const order = (await call('GET', '/api/rules')).rules.filter((r) => r.layer !== 'Addition' && !r.draft).sort((a, b) => a.priority - b.priority).map((r) => r.name);
  if (order[0] !== 'Portes ouvertes — Conservatoire' || order[1] !== 'Direction' || !order.includes('Équipe commerciale (par un collègue)')) fail('Nouvel ordre non enregistré : ' + order);
  if (!(await call('GET', '/api/rules')).rules.some((r) => r.id === voeux.id && r.draft)) fail('Le brouillon de bannière doit survivre au changement d\'ordre');

  // Menu secondaire au clavier : Échap le referme.
  await page.locator('#assign-list .assign-row').first().locator('.more-menu summary').focus();
  await page.keyboard.press('Enter');
  await page.waitForSelector('.more-menu[open]');
  await page.keyboard.press('Escape');
  await page.waitForSelector('.more-menu[open]', { state: 'detached' });

  // ---------- fiche de la campagne : avant / pendant / après, actions ----------
  await page.locator('#assign-list .assign-row').first().locator('a:has-text("Voir la fiche")').click();
  await page.waitForSelector('#campagne-sentence');
  if (!page.url().includes('#/campagne/' + draft.id)) fail('Fiche de campagne attendue : ' + page.url());
  await page.waitForSelector('#campagne-count >> text=43 personnes le premier jour'); // la directrice aussi, depuis le nouvel ordre
  await page.waitForSelector('#campagne-state >> text=Prête à envoyer');
  await page.waitForFunction(() => document.querySelectorAll('#campagne-abc .abc-col .abc-what').length === 3, null, { timeout: 15000 });
  const abc = await page.$$eval('#campagne-abc .abc-col', (cols) => cols.map((c) => c.innerText));
  if (!abc[0].includes('Avant') || !abc[0].includes('« Signature classique »')) fail('Avant : ' + abc[0]);
  if (!abc[1].includes('Pendant') || !abc[1].includes('« Portes ouvertes » + bannière « Noël »')) fail('Pendant : ' + abc[1]);
  if (!abc[2].includes('Après') || !abc[2].includes('« Signature classique »')) fail('Après : ' + abc[2]);
  if ((await page.locator('#campagne-abc iframe').count()) !== 3) fail('Trois aperçus attendus');
  await page.screenshot({ path: shots + '/ux-affectations-fiche-campagne.png', fullPage: true });
  // Prolonger d'une semaine : la console le dit, et dit que ça partira au prochain envoi.
  await page.click('#campagne-dates');
  await page.waitForSelector('.side-panel[open] #dates-until');
  await page.click('.side-panel[open] button:has-text("D\'une semaine")');
  const longer = iso(plusDays(new Date(until + 'T12:00:00'), 7));
  if ((await page.inputValue('#dates-until')) !== longer) fail('Prolongation d\'une semaine : ' + (await page.inputValue('#dates-until')));
  await page.click('#dates-save');
  await page.waitForSelector('#campagne-notice >> text=Nouvelles dates enregistrées');
  await page.waitForSelector('#campagne-notice >> text=prochain envoi aux PC');
  if ((await call('GET', '/api/rules')).rules.find((r) => r.id === draft.id).validUntil !== longer) fail('Dates non enregistrées');
  // Arrêter puis reprendre.
  await page.click('#campagne-stop');
  await page.waitForSelector('dialog[open] >> text=Rien n\'est supprimé');
  await page.click('dialog[open] button:has-text("Arrêter")');
  await page.waitForSelector('#campagne-resume');
  if ((await call('GET', '/api/rules')).rules.find((r) => r.id === draft.id).enabled !== false) fail('Campagne non arrêtée');
  await page.click('#campagne-resume');
  await page.click('dialog[open] button:has-text("Reprendre")');
  await page.waitForSelector('#campagne-stop');
  if ((await call('GET', '/api/rules')).rules.find((r) => r.id === draft.id).enabled === false) fail('Campagne non reprise');
  // Dupliquer : formulaire prérempli, gardé pour plus tard.
  await page.click('#campagne-duplicate');
  await page.waitForSelector('h1:has-text("Choisir qui reçoit une signature")');
  if ((await page.inputValue('#rule-name')) !== 'Copie de Portes ouvertes — Conservatoire') fail('Copie mal préremplie : ' + (await page.inputValue('#rule-name')));
  await page.click('#rule-save-draft');
  await page.waitForSelector('#draft-list .assign-row.recent');
  // Fiche d'une bannière : la bannière s'ajoute sous la signature de chacun.
  await page.goto(base + '#/campagne/' + noel.id);
  await page.waitForSelector('#campagne-sentence >> text=La bannière « Noël » est ajoutée sous la signature de tout le personnel');
  await page.waitForFunction(() => document.querySelectorAll('#campagne-abc .abc-col .abc-what').length === 3, null, { timeout: 15000 });
  if (!(await page.innerText('#campagne-abc .abc-col.during')).includes('+ bannière « Noël »')) fail('Pendant : la bannière doit apparaître sous la signature');
  await page.waitForSelector('#campagne-summary >> text=Sous quelle signature');

  // ---------- signature de chacun (date de la campagne), retour avec les filtres ----------
  await page.goto(base + '#/rules');
  await page.locator('#assign-list .assign-row').first().locator('.assign-who').click();
  await page.waitForSelector('#result-count');
  if (!page.url().includes('date=' + from)) fail('« Signature de chacun » doit s\'ouvrir au premier jour de la campagne : ' + page.url());
  await page.waitForSelector('#result-count:has-text("43 adresses sur")'); // 42 + la directrice, désormais servie par la campagne
  await page.waitForSelector('#result-active >> text=Portes ouvertes — Conservatoire');
  await page.waitForSelector('#result-active >> text=Date');
  if ((await page.locator('#view thead th').count()) !== 2) fail('Signature de chacun : deux colonnes attendues');
  if (!(await page.innerText('#view tbody')).includes('+ bannière « Noël »')) fail('Les bannières doivent apparaître sous la signature');
  await page.fill('#result-search', 'prof0');
  await page.waitForSelector('#result-count:has-text("9 adresses sur")');
  if (!page.url().includes('q=prof0')) fail('La recherche doit être dans l\'adresse : ' + page.url());
  await page.waitForSelector('#result-why summary');
  if (await page.getAttribute('#result-why', 'open') !== null) fail('« Pourquoi cette signature ? » doit être replié');
  await page.click('#result-why summary');
  await page.waitForSelector('#result-why >> text=reçoit la signature « Portes ouvertes » : la ligne « Portes ouvertes — Conservatoire »');
  await page.screenshot({ path: shots + '/ux-affectations-qui-recoit-quoi.png', fullPage: true });
  await page.click('#result-why a:has-text("Ligne « Portes ouvertes — Conservatoire »")');
  await page.waitForSelector('h1:has-text("Modifier « Portes ouvertes — Conservatoire »")');
  await page.click('#back-link a');
  await page.waitForSelector('#result-search');
  if ((await page.inputValue('#result-search')) !== 'prof0') fail('Le retour doit retrouver la recherche');

  // ---------- tablette : pas de débordement, vérification sous le formulaire ----------
  await page.setViewportSize({ width: 820, height: 1180 });
  for (const view of ['#/rules', '#/rules?regle=direction', '#/result', '#/campagne/' + draft.id, '#/campagne/' + noel.id]) {
    await page.goto(base + view);
    await page.waitForSelector('h1');
    await page.waitForTimeout(600);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    if (overflow > 2) fail('Débordement horizontal sur ' + view + ' (tablette) : ' + overflow + ' px');
  }
  await page.goto(base + '#/rules');
  await page.waitForSelector('#assign-list .assign-who');
  await page.screenshot({ path: shots + '/ux-affectations-liste-tablette.png', fullPage: true });
  await page.goto(base + '#/rules?nouvelle=1&modele=' + encodeURIComponent(created.id));
  await page.waitForSelector('#step-sig');
  await page.screenshot({ path: shots + '/ux-affectations-formulaire-tablette.png', fullPage: true });
  await page.goto(base + '#/campagne/' + draft.id);
  await page.waitForFunction(() => document.querySelectorAll('#campagne-abc .abc-col .abc-what').length === 3, null, { timeout: 15000 });
  await page.screenshot({ path: shots + '/ux-affectations-fiche-tablette.png', fullPage: true });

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
  t0 = Date.now();
  await page.goto(base + '#/campagne/' + noel.id);
  await page.waitForFunction(() => document.querySelectorAll('#campagne-abc .abc-col .abc-what').length === 3, null, { timeout: 15000 });
  const sheetTime = Date.now() - t0;
  if ((await page.locator('#campagne-person option').count()) > 200) fail('Liste des personnes de la fiche : 200 au plus');
  await page.goto(base + '#/result');
  await page.waitForSelector('#result-more:not([hidden])', { timeout: 15000 });
  if ((await page.locator('#view tbody tr').count()) > 200) fail('« Signature de chacun » doit s\'afficher par paquets');
  if (listTime > 8000 || formTime > 8000 || resultTime > 8000 || sheetTime > 8000) fail('Trop lent avec 3 000 personnes : liste ' + listTime + ' ms, formulaire ' + formTime + ' ms, signature de chacun ' + resultTime + ' ms, fiche ' + sheetTime + ' ms');
  console.log('Annuaire de 3 000 personnes : liste ' + listTime + ' ms, formulaire ' + formTime + ' ms, signature de chacun ' + resultTime + ' ms, fiche ' + sheetTime + ' ms');

  if (/\b(null|undefined|NaN)\b/.test(await page.innerText('#view'))) fail('Texte « null », « undefined » ou « NaN » affiché');
  if (errors.length) fail('Erreurs dans la console du navigateur : ' + errors.join(' | '));
  await browser.close();
  console.log('Parcours destinataires et périodes : OK');
})().catch((e) => { console.error(e); process.exit(1); });
