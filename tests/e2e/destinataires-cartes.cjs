// « Destinataires et périodes » en cartes (demande du 24 novembre 2026) : une carte par signature (qui la reçoit, quand,
// combien), une frise de trois mois, « À décider » quand deux groupes donnent chacun une signature aux mêmes personnes,
// les jours de la semaine (Camille : « Pôle Culture » le lundi et le mardi, « Pôle Sport » les autres jours) et
// l'avertissement au moment de choisir des destinataires qui ont déjà une autre signature. La plus précise l'emporte :
// aucun ordre à gérer. Usage : node tests/e2e/destinataires-cartes.cjs http://127.0.0.1:5092/ <dossier captures>
const { chromium } = require('playwright');

const fail = (message) => { throw new Error(message); };

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  const call = async (method, path, body, csv) => {
    const r = await fetch(new URL(path, base), { method, headers: { 'Content-Type': csv ? 'text/csv' : 'application/json', 'X-SigMgr-Csrf': '1' }, body: csv ? body : body ? JSON.stringify(body) : undefined });
    const text = await r.text();
    if (!r.ok) fail(method + ' ' + path + ' : ' + r.status + ' ' + text);
    return text ? JSON.parse(text) : null;
  };

  // ---------- données fictives ----------
  const lines = ['email;nom affiché;fonction;service;groupes;type;actif',
    'camille.rousseau@exemple.fr;Camille Rousseau;Chargée de mission;Sport;Pôle Sport;;oui',
    'noreply@exemple.fr;Notifications automatiques;;;Comptes techniques;technique;oui'];
  for (let i = 1; i <= 12; i++) lines.push('mixte' + String(i).padStart(2, '0') + '@exemple.fr;Mixte ' + String(i).padStart(2, '0') + ';Professeur et vendeur;Conservatoire;Conservatoire,Ventes;;oui');
  for (let i = 1; i <= 20; i++) lines.push('prof' + String(i).padStart(2, '0') + '@exemple.fr;Professeur ' + String(i).padStart(2, '0') + ';Professeur;Conservatoire;Conservatoire;;oui');
  for (let i = 1; i <= 6; i++) lines.push('vendeur' + i + '@exemple.fr;Vendeur ' + i + ';Commercial;Ventes;Ventes;;oui');
  await call('POST', '/api/directory/import', lines.join('\n'), true);
  const template = async (name, text) => {
    const created = await call('POST', '/api/templates', { name, copyFrom: 'classique' });
    const t = await call('GET', '/api/templates/' + created.id);
    t.blocks.splice(0, 0, { type: 'text', text });
    await call('PUT', '/api/templates/' + created.id, t);
    return created.id;
  };
  const conservatoire = await template('Conservatoire', 'Conservatoire de Montval');
  const culture = await template('Pôle Culture', 'Pôle Culture — Ville de Montval');
  const sport = await template('Pôle Sport', 'Pôle Sport — Ville de Montval');
  const save = async (rule) => (await call('PUT', '/api/rules/nouvelle', { enabled: true, exclusions: [], action: 'ApplyTemplate', lock: 'Enforced', priority: 0, ...rule })).rule;
  const conservatoireRule = await save({ name: 'Conservatoire', target: { kind: 'Group', value: 'Conservatoire' }, templateId: conservatoire });
  await save({ name: 'Pôle Sport', target: { kind: 'Group', value: 'Pôle Sport' }, templateId: sport });
  const camilleRule = await save({ name: 'Camille au Pôle Culture', target: { kind: 'User', value: 'camille.rousseau@exemple.fr' }, templateId: culture, days: ['Monday', 'Tuesday'] });
  if (JSON.stringify(camilleRule.days) !== JSON.stringify(['Monday', 'Tuesday'])) fail('Jours non enregistrés : ' + JSON.stringify(camilleRule));
  const ventes = (await call('GET', '/api/rules')).rules.find((r) => r.target && r.target.value === 'Ventes');
  if (!ventes) fail('Signature des Ventes absente des données de démonstration');

  // Moteur : Camille reçoit « Pôle Culture » un lundi, « Pôle Sport » un mercredi (aucun ordre à gérer).
  const monday = new Date(); while (monday.getDay() !== 1) monday.setDate(monday.getDate() + 1);
  const iso = (d) => d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
  const wednesday = new Date(monday); wednesday.setDate(monday.getDate() + 2);
  const onMonday = await call('GET', '/api/rules/explain?address=camille.rousseau@exemple.fr&date=' + iso(monday));
  const onWednesday = await call('GET', '/api/rules/explain?address=camille.rousseau@exemple.fr&date=' + iso(wednesday));
  if (onMonday.templateId !== culture) fail('Le lundi, Camille doit recevoir « Pôle Culture » : ' + onMonday.summary);
  if (onWednesday.templateId !== sport) fail('Le mercredi, Camille doit recevoir « Pôle Sport » : ' + onWednesday.summary);

  const browser = await chromium.launch();
  const errors = [];
  try {
    const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'fr-FR' });
    const page = await context.newPage();
    page.on('pageerror', (e) => errors.push(e.message));
    page.on('console', (m) => { if (m.type() === 'error' && !/Failed to load resource/.test(m.text())) errors.push(m.text()); });

    // ---------- l'écran : cartes, frise, « À décider » ----------
    await page.goto(base + '#/rules');
    await page.waitForSelector('#assign-list .sig-card');
    const text = await page.locator('main').innerText();
    if (/de haut en bas|Changer l'ordre|plus haut dans la liste/.test(text)) fail('L\'écran parle encore d\'ordre : ' + text.slice(0, 400));
    if (!text.includes('la plus précise l\'emporte')) fail('La règle « la plus précise l\'emporte » doit être dite');
    const camilleCard = page.locator('.sig-card[data-rule-id="' + camilleRule.id + '"]');
    const camilleText = await camilleCard.innerText();
    for (const expected of ['Pôle Culture', 'Camille Rousseau', 'Le lundi et le mardi', 'Les autres jours']) {
      if (!camilleText.includes(expected)) fail('Carte de Camille : « ' + expected + ' » attendu dans ' + camilleText);
    }
    const conservatoireCard = await page.locator('.sig-card[data-rule-id="' + conservatoireRule.id + '"]').innerText();
    if (!conservatoireCard.includes('Groupe Conservatoire') || !conservatoireCard.includes('Tout le temps')) fail('Carte du Conservatoire : ' + conservatoireCard);
    await page.waitForSelector('#rules-schedule .schedule-row[data-rule-id="' + camilleRule.id + '"] .schedule-bar.bar-days');
    if (!(await page.innerText('#rules-schedule')).includes('aujourd\'hui')) fail('La frise doit marquer aujourd\'hui');
    // 12 personnes sont à la fois dans « Ventes » et « Conservatoire » : à décider, une fois.
    await page.waitForSelector('#rules-conflicts');
    const decide = await page.innerText('#rules-conflicts');
    if (!decide.includes('12 personnes')) fail('« À décider » doit compter 12 personnes : ' + decide);
    if (!decide.includes('« Conservatoire »')) fail('« À décider » doit proposer « Conservatoire » : ' + decide);
    await page.waitForSelector('.sig-card .sig-card-count[data-count]');
    await page.screenshot({ path: shots + '/destinataires-cartes-1-ecran.png', fullPage: true });

    await page.click('#rules-conflicts .decide-choice[data-rule-id="' + conservatoireRule.id + '"]');
    await page.waitForSelector('#toast .notification >> text=recevront « Conservatoire »');
    // L'écran est relu après le choix : « À décider » disparaît (plus aucune égalité).
    await page.waitForSelector('#rules-conflicts', { state: 'detached', timeout: 10000 }).catch(() => fail('Le conflit décidé doit disparaître de « À décider »'));
    await page.waitForSelector('#assign-list .sig-card');
    const after = (await call('GET', '/api/rules')).rules.find((r) => r.id === conservatoireRule.id);
    if (!(after.winsOver || []).includes(ventes.id)) fail('Choix non enregistré : ' + JSON.stringify(after));
    const mixte = await call('GET', '/api/rules/explain?address=mixte01@exemple.fr');
    if (mixte.templateId !== conservatoire) fail('Les 12 personnes doivent recevoir « Conservatoire » : ' + mixte.summary);

    // ---------- « Changer les dates » : directement à l'étape « Quand ? », jours déjà cochés ----------
    await camilleCard.locator('a:has-text("Changer les dates")').click();
    await page.waitForSelector('#step-when');
    if (!(await page.isChecked('#rule-day-Monday')) || !(await page.isChecked('#rule-day-Tuesday')) || await page.isChecked('#rule-day-Wednesday')) fail('Jours mal repris dans le formulaire');
    await page.check('#rule-day-Wednesday');
    await page.waitForSelector('#rule-sentence >> text=du lundi au mercredi');
    await page.screenshot({ path: shots + '/destinataires-cartes-2-jours.png', fullPage: true });
    // Décocher tous les jours : refusé à côté des cases.
    await page.uncheck('#rule-day-Monday'); await page.uncheck('#rule-day-Tuesday'); await page.uncheck('#rule-day-Wednesday');
    await page.waitForSelector('#rule-days-error:not([hidden])');
    await page.check('#rule-day-Monday'); await page.check('#rule-day-Tuesday'); await page.check('#rule-day-Wednesday');
    await page.click('#rule-save');
    await page.waitForSelector('#rules-done');
    if (!(await page.locator('.sig-card[data-rule-id="' + camilleRule.id + '"]').innerText()).includes('Du lundi au mercredi')) fail('Carte non mise à jour (jours)');

    // ---------- avertissement : des destinataires ont déjà une autre signature ----------
    await page.goto(base + '#/rules?nouvelle=1&modele=' + encodeURIComponent(culture));
    await page.waitForSelector('h1:has-text("Donner une signature à des personnes")');
    await page.focus('#target-search');
    await page.keyboard.type('conserv');
    await page.waitForSelector('#target-search-list:not([hidden]) >> text=Groupe Conservatoire');
    await page.keyboard.press('Enter');
    await page.waitForSelector('#rule-overlap-box');
    // Le groupe a déjà « Conservatoire » : la question est posée tout de suite (pas de liste à ranger).
    await page.waitForSelector('#rule-overlap-box >> text=32 personnes sont aussi dans un groupe');
    if (!(await page.innerText('#rule-overlap-box')).includes('« Conservatoire »')) fail('L\'avertissement doit nommer la signature actuelle');
    await page.check('#rule-tie-mine');
    await page.waitForSelector('#check-applied strong:text-is("32")');
    const overlap = await page.innerText('#rule-overlap-box');
    if (!overlap.includes('les faire passer à celle-ci')) fail('Choix attendu : ' + overlap);
    await page.screenshot({ path: shots + '/destinataires-cartes-3-avertissement.png', fullPage: true });
    await page.click('#rule-save');
    await page.waitForSelector('#rules-done');
    if (await page.locator('#rules-conflicts').count()) fail('Question déjà réglée dans le formulaire : rien à décider');
    const prof = await call('GET', '/api/rules/explain?address=prof01@exemple.fr');
    if (prof.templateId !== culture) fail('Le Conservatoire doit passer à « Pôle Culture » : ' + prof.summary);
    await context.close();
  } finally {
    await browser.close();
  }
  if (errors.length) fail('Erreurs JavaScript : ' + errors.join(' | '));
  console.log('Parcours « Destinataires et périodes » en cartes (frise, à décider, jours de la semaine, avertissement) : OK');
})().catch((e) => { console.error(e); process.exit(1); });
