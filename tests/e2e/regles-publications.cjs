// Parcours « Affectations (règles) et publications » dans Chromium (Playwright requis).
// Usage : node tests/e2e/regles-publications.cjs http://127.0.0.1:5092/ <dossier captures>
// Console neuve (données de démonstration) : destinataires et périodes (ordre, exceptions, dupliquer en brouillon, pour
// qui), signature de chacun (recherche, filtres, export, pourquoi), publications (historique, changements, postes,
// retour arrière). La partie « destinataires » suit la refonte (chantier R2) ; la partie envois relève du chantier R3.
const { chromium } = require('playwright');

const fail = (message) => { throw new Error(message); };

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1360, height: 900 } });
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(e.message));
  const call = async (method, path, body) => {
    const r = await fetch(new URL(path, base), { method, headers: { 'Content-Type': 'application/json', 'X-SigMgr-Csrf': '1' }, body: body ? JSON.stringify(body) : undefined });
    const text = await r.text();
    return { status: r.status, text, json: () => JSON.parse(text) };
  };
  const names = () => page.$$eval('#assign-list .assign-row', (rows) => rows.map((r) => r.querySelector('.assign-name').textContent));
  const row = async (name) => {
    const index = (await names()).indexOf(name);
    if (index < 0) fail('Ligne introuvable : ' + name);
    return page.locator('#assign-list .assign-row').nth(index);
  };

  // ---------- Destinataires et périodes (anciennement « Affectations ») : liste lisible, formulaire guidé ----------
  await page.goto(base + '#/rules');
  await page.waitForSelector('#assign-list .assign-row');
  const initial = await names();
  if (initial.join('|') !== 'Comptes techniques : aucune signature|Boîtes partagées|Équipe commerciale|Tous les utilisateurs') fail('Ordre initial inattendu : ' + initial);
  await page.waitForSelector('#assign-list .assign-row:has-text("Le groupe Ventes reçoit la signature « Équipe commerciale ».")');
  // Nombre de personnes calculé pour chaque ligne.
  await page.waitForFunction(() => {
    const r = [...document.querySelectorAll('#assign-list .assign-row')].find((li) => li.querySelector('.assign-name').textContent === 'Équipe commerciale');
    return r && r.querySelector('.assign-who') && r.querySelector('.assign-who').textContent === '2 personnes';
  }, null, { timeout: 8000 });

  // Modifier : exception (David exclu de l'équipe commerciale), vérification mise à jour avant même d'enregistrer.
  await (await row('Équipe commerciale')).locator('a:has-text("Modifier")').click();
  await page.waitForSelector('#check-applied >> text=2');
  await page.click('#target-exceptions > summary');
  await page.fill('#target-except', 'david');
  await page.waitForSelector('#target-except-list:not([hidden]) >> text=David Nguyen');
  await page.keyboard.press('Enter');
  await page.waitForSelector('#audience-box ul.chips[aria-label="Exceptions"] >> text=David Nguyen');
  await page.waitForSelector('#check-gap >> text=David Nguyen');
  await page.waitForSelector('#check-gap >> text=exclu(e) par une exception');
  await page.waitForFunction(() => document.querySelector('#check-applied strong') && document.querySelector('#check-applied strong').textContent === '1');
  await page.screenshot({ path: shots + '/regles-details-exceptions.png', fullPage: true });
  await page.click('#rule-save');
  await page.waitForSelector('#assign-list .assign-row.recent');

  // Ordre au clavier : mode « Changer l'ordre », « Équipe commerciale » remonte d'un cran (poignée + flèche haut),
  // puis validation après bilan.
  if (await page.locator('#assign-list .drag-handle').count()) fail('Poignées visibles hors du mode « Changer l\'ordre »');
  await page.click('#order-mode');
  await (await row('Équipe commerciale')).locator('.drag-handle').focus();
  await page.keyboard.press('ArrowUp');
  await page.waitForSelector('#rules-live:has-text("2e sur")');
  if ((await names())[1] !== 'Équipe commerciale') fail('Déplacement clavier non appliqué : ' + (await names()));
  const focused = await page.evaluate(() => document.activeElement && document.activeElement.classList.contains('drag-handle') && document.activeElement.closest('li').querySelector('.assign-name').textContent);
  if (focused !== 'Équipe commerciale') fail('Le focus doit suivre l\'affectation déplacée');
  await page.waitForSelector('#order-panel:not([hidden]) >> text=Personne ne change de signature');

  // Ordre à la souris : glisser « Boîtes partagées » tout en haut.
  await (await row('Boîtes partagées')).locator('.drag-handle').dragTo(page.locator('#assign-list .assign-row').first());
  await page.waitForFunction(() => document.querySelector('#assign-list .assign-row .assign-name').textContent === 'Boîtes partagées', null, { timeout: 5000 });
  await page.waitForSelector('#order-validate:not([disabled])');
  await page.click('#order-validate');
  await page.waitForSelector('#order-panel[hidden]', { state: 'attached' });

  // Dupliquer (menu secondaire) : formulaire prérempli, copie gardée pour plus tard (brouillon, jamais envoyé).
  await (await row('Équipe commerciale')).locator('.more-menu summary').click();
  await page.click('.more-menu[open] button:has-text("Dupliquer")');
  await page.waitForSelector('h1:has-text("Choisir qui reçoit une signature")');
  if ((await page.inputValue('#rule-name')) !== 'Copie de Équipe commerciale') fail('Copie mal préremplie');
  await page.click('#rule-save-draft');
  await page.waitForSelector('#draft-list .assign-row.recent:has-text("Le groupe Ventes")');
  await page.waitForSelector('#rules-done >> text=Brouillon enregistré');

  const saved = (await call('GET', '/api/rules')).json().rules;
  const order = saved.sort((a, b) => a.priority - b.priority).map((r) => r.name);
  if (order.join('|') !== 'Boîtes partagées|Comptes techniques : aucune signature|Équipe commerciale|Copie de Équipe commerciale|Tous les utilisateurs') fail('Ordre enregistré inattendu : ' + order);
  const ventes = saved.find((r) => r.id === 'ventes');
  if (!ventes || ventes.exclusions.length !== 1 || ventes.exclusions[0].value !== 'david.nguyen@exemple.fr') fail('Exception non enregistrée');
  const copy = saved.find((r) => r.name === 'Copie de Équipe commerciale');
  if (!copy || copy.draft !== true || copy.id === 'ventes' || !copy.id) fail('Copie mal enregistrée');
  await page.reload();
  await page.waitForSelector('#assign-list .assign-row');
  if ((await names())[0] !== 'Boîtes partagées') fail('Ordre perdu après rechargement');
  await page.screenshot({ path: shots + '/regles.png', fullPage: true });

  // ---------- Signature de chacun (anciennement « Qui reçoit quoi ») ----------
  await page.goto(base + '#/result');
  await page.waitForSelector('#result-search');
  await page.fill('#result-search', 'bruno');
  await page.waitForSelector('#result-count:has-text("1 adresse sur")');
  // Pourquoi (replié) : David passe à la règle par défaut à cause de l'exception.
  await page.fill('#result-search', 'david');
  await page.waitForSelector('#result-count:has-text("1 adresse sur")');
  await page.locator('tbody tr:not([hidden])').first().focus();
  await page.keyboard.press('Enter');
  await page.waitForSelector('#result-detail h2:has-text("David Nguyen")');
  await page.click('#result-why summary');
  await page.waitForSelector('#result-why >> text=David Nguyen reçoit la signature « Signature classique »');
  await page.waitForSelector('#result-why .why-step.excluded:has-text("en est exclue (exception)")');
  await page.screenshot({ path: shots + '/qui-recoit-quoi-pourquoi.png', fullPage: true });
  // Filtre « Aucune signature » (panneau « Filtres ») et export correspondant.
  await page.fill('#result-search', '');
  await page.click('#result-filters-toggle');
  await page.selectOption('#result-template', 'none');
  await page.waitForSelector('#result-active >> text=Aucune signature');
  // Échap referme le panneau ; le filtre reste visible en puce.
  await page.focus('#result-template');
  await page.keyboard.press('Escape');
  await page.waitForSelector('#result-filters', { state: 'hidden' });
  if (!(await page.evaluate(() => document.activeElement && document.activeElement.id === 'result-filters-toggle'))) fail('Échap : le focus doit revenir sur « Filtres »');
  const visible = await page.$$eval('tbody tr:not([hidden])', (rows) => rows.map((r) => r.innerText));
  if (visible.length !== 1 || !visible[0].includes('noreply@exemple.fr')) fail('Filtre « Aucune signature » : ' + visible);
  const href = await page.getAttribute('#result-export', 'href');
  if (!href.includes('template=none')) fail('Export sans le filtre : ' + href);
  const [download] = await Promise.all([page.waitForEvent('download'), page.click('#result-export')]);
  if (!/^signature-de-chacun-\d{4}-\d{2}-\d{2}\.csv$/.test(download.suggestedFilename())) fail('Nom d\'export inattendu : ' + download.suggestedFilename());
  const csv = await (await call('GET', href)).text;
  if (!csv.includes('noreply@exemple.fr') || csv.includes('alice.martin@exemple.fr')) fail('Export filtré incorrect');
  // Lien « Voir ces personnes » depuis une ligne : filtre par ligne.
  await page.goto(base + '#/result/rule:ventes');
  await page.waitForSelector('#result-rule', { state: 'attached' }); // dans le panneau « Filtres » (replié)
  if ((await page.inputValue('#result-rule')) !== 'ventes') fail('Filtre par règle non prérempli');
  await page.waitForSelector('#result-active >> text=Équipe commerciale');
  const ruleRows = await page.$$eval('tbody tr:not([hidden])', (rows) => rows.map((r) => r.innerText));
  if (ruleRows.length !== 1 || !ruleRows[0].includes('Bruno Leroy')) fail('Filtre par règle : ' + ruleRows);

  // ---------- Publications (revue d'impact, suivi, retour arrière) ----------
  await page.goto(base + '#/publications');
  await page.waitForSelector('#pending-changes >> text=Rien n\'a encore été publié');
  await page.click('#publish-button');
  await page.waitForSelector('.review-dialog >> text=Vérifier avant la première publication');
  await page.click('#review-publish');
  await page.waitForSelector('#publication-summary >> text=Version 1 publiée', { timeout: 8000 });
  await page.goto(base + '#/publications');
  await page.waitForSelector('#pending-changes >> text=Tout est publié');

  // Changement d'affectation (Ventes → signature classique) : la revue dit ce qui change, adresse par adresse.
  const rules = (await call('GET', '/api/rules')).json().rules;
  rules.find((r) => r.id === 'ventes').templateId = 'classique';
  if ((await call('PUT', '/api/rules', rules)).status !== 200) fail('Affectations non enregistrées');
  await page.reload();
  await page.waitForSelector('#pending-changes >> text=Modifié depuis la version 1 : les affectations');
  await page.click('#pending-review');
  await page.waitForSelector('.review-dialog >> text=Équipe commerciale');
  await page.waitForSelector('#review-changed >> text=Bruno Leroy');
  await page.screenshot({ path: shots + '/publications-revue.png' });
  await page.click('#review-publish');
  await page.waitForSelector('#publication-summary >> text=Version 2 publiée', { timeout: 8000 });
  await page.waitForSelector('#publication-summary >> text=Ce qui a changé depuis la version 1');
  await page.click('#publication-summary .pub-changes > summary'); // détail replié
  await page.waitForSelector('#publication-summary >> text=Affectations : 1 modifié(s)');

  // Un poste encore en version 1 : « signalée par 0 poste sur 1 connu », et le poste en retard est nommé.
  const agentId = 'b'.repeat(32);
  if ((await call('POST', '/api/agent/checkin', { agentId, machine: 'PC-COMPTA', user: 'zoe', officeVersion: '16.0', accounts: ['bruno.leroy@exemple.fr'], activeVersion: 0 })).status !== 200) fail('Présentation de l\'agent refusée');
  await call('POST', '/api/agent/report', { agentId, appliedVersion: 1, accounts: [], corrections: 0, message: '' });
  await page.reload();
  await page.waitForSelector('#publication-fleet >> text=Version 2 signalée par 0 poste sur 1 connu');
  await page.waitForSelector('#publication-fleet >> text=PC-COMPTA');
  await page.waitForSelector('#publication-fleet >> text=Version 1 appliquée');
  await page.screenshot({ path: shots + '/publications-suivi.png', fullPage: true });

  // Retour arrière : bilan avec l'annuaire actuel, puis la version 1 est republiée comme version 3.
  await page.goto(base + '#/publications');
  await page.click('#publication-1 .row-menu > summary'); // actions rares dans le menu « ⋯ »
  await page.click('#publication-1 button:has-text("Revenir à cette version")');
  await page.waitForSelector('.review-dialog >> text=nouvelle version 3');
  await page.waitForSelector('.review-dialog >> text=l\'annuaire d\'aujourd\'hui');
  await page.screenshot({ path: shots + '/publications-retour-confirmation.png', fullPage: true });
  await page.click('.review-dialog button:has-text("Annuler")');
  if (await page.isVisible('.review-dialog')) fail('Annuler doit fermer le bilan du retour arrière');
  await page.click('#publication-1 .row-menu > summary'); // actions rares dans le menu « ⋯ »
  await page.click('#publication-1 button:has-text("Revenir à cette version")');
  await page.click('#restore-confirm');
  await page.waitForSelector('#publication-summary >> text=Retour au contenu de la version 1', { timeout: 8000 });
  await page.goto(base + '#/publications');
  await page.waitForSelector('#publication-3 >> text=Retour à la version 1');
  await page.waitForSelector('#publication-3 >> text=En place');
  const status = (await call('GET', '/api/status')).json();
  if (status.lastPublishedVersion !== 3) fail('Version publiée attendue : 3, obtenue : ' + status.lastPublishedVersion);
  if ((await call('GET', '/api/rules')).json().rules.find((r) => r.id === 'ventes').templateId !== 'commercial') fail('Affectations de la version 1 non rétablies');
  if (/\b(null|undefined)\b/.test(await page.innerText('#view'))) fail('Texte « null » ou « undefined » affiché dans Publications');
  await page.screenshot({ path: shots + '/publications-retour-arriere.png', fullPage: true });

  // Petit écran : rien ne déborde horizontalement sur la page.
  await page.setViewportSize({ width: 420, height: 800 });
  for (const view of ['#/rules', '#/result', '#/publications']) {
    await page.goto(base + view);
    await page.waitForSelector('h1');
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    if (overflow > 2) fail('Débordement horizontal sur ' + view + ' : ' + overflow + ' px');
  }

  if (errors.length) fail('Erreurs dans la console du navigateur : ' + errors.join(' | '));
  await browser.close();
  console.log('Parcours règles et publications : OK');
})().catch((e) => { console.error(e); process.exit(1); });
