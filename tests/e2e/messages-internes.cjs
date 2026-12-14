// Signature selon les destinataires (demande du 25 novembre 2026) : une signature courte entre collègues, la signature
// complète dès qu'un destinataire est extérieur. Réglages : domaines de l'organisation (repris de Personnes et services,
// plus un domaine ajouté). Destinataires et périodes : « Pour quels messages ? » → « Messages internes seulement »,
// avertissement, carte. Signature de chacun : « Messages internes : « Courte » ». Envoi aux PC : le paquet porte les
// domaines et la signature des messages internes.
// Usage : node tests/e2e/messages-internes.cjs http://127.0.0.1:5092/ <dossier captures>
const { chromium } = require('playwright');

const fail = (message) => { throw new Error(message); };

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  const call = async (method, path, body) => {
    const r = await fetch(new URL(path, base), { method, headers: { 'Content-Type': 'application/json', 'X-SigMgr-Csrf': '1' }, body: body ? JSON.stringify(body) : undefined });
    const text = await r.text();
    if (!r.ok) fail(method + ' ' + path + ' : ' + r.status + ' ' + text);
    return text ? JSON.parse(text) : null;
  };
  const created = await call('POST', '/api/templates', { name: 'Courte', copyFrom: 'classique' });
  const courte = await call('GET', '/api/templates/' + created.id);
  courte.blocks.splice(0, 0, { type: 'text', text: 'Signature courte entre collègues' });
  await call('PUT', '/api/templates/' + created.id, courte);

  const browser = await chromium.launch();
  const errors = [];
  try {
    const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'fr-FR' });
    const page = await context.newPage();
    page.on('pageerror', (e) => errors.push(e.message));
    page.on('console', (m) => { if (m.type() === 'error' && !/Failed to load resource/.test(m.text())) errors.push(m.text()); });

    // ---------- Réglages : domaines de l'organisation ----------
    await page.goto(base + '#/settings');
    await page.waitForSelector('#settings-messages');
    const auto = await page.innerText('#settings-internal-auto');
    if (!auto.includes('exemple.fr')) fail('Domaines repris de Personnes et services attendus : ' + auto);
    await page.fill('#settings-internal-domains', 'mairie annexe');
    await page.waitForSelector('#settings-internal-domains-error:not([hidden])');
    await page.fill('#settings-internal-domains', 'Mairie-Annexe.fr, @ancien-domaine.fr');
    await page.waitForSelector('#settings-internal-domains-error', { state: 'hidden' });
    await page.click('#settings-save');
    await page.waitForSelector('text=Réglages enregistrés');
    const settings = await call('GET', '/api/settings');
    const saved = (settings.settings || {}).internalDomains || [];
    if (saved.join(',') !== 'mairie-annexe.fr,ancien-domaine.fr' && [...saved].sort().join(',') !== 'ancien-domaine.fr,mairie-annexe.fr') fail('Domaines non enregistrés : ' + JSON.stringify(saved));
    await page.locator('#settings-messages').screenshot({ path: shots + '/messages-internes-1-reglages.png' });

    // ---------- Donner « Courte » à tout le personnel, pour les messages internes ----------
    await page.goto(base + '#/rules?nouvelle=1&modele=' + encodeURIComponent(created.id));
    await page.waitForSelector('h1:has-text("Donner une signature à des personnes")');
    await page.click('#target-all');
    await page.click('#rule-messages-internal');
    await page.waitForSelector('#rule-sentence >> text=pour les messages internes');
    const sentence = await page.innerText('#rule-sentence');
    if (!/Tout le personnel reçoit la signature « Courte » pour les messages internes\./.test(sentence)) fail('Phrase inattendue : ' + sentence);
    if (!(await page.innerText('#rule-messages-help')).includes('au moins un destinataire extérieur')) fail('L\'aide doit dire quand un message est externe');
    // Vérification calculée pour les messages internes.
    await page.waitForSelector('#rule-overlap-box >> text=pour leurs messages internes');
    await page.screenshot({ path: shots + '/messages-internes-2-formulaire.png', fullPage: true });
    await page.click('#rule-save');
    await page.waitForSelector('#rules-done');
    const rule = (await call('GET', '/api/rules')).rules.find((r) => r.templateId === created.id);
    if (!rule || rule.messages !== 'Internal') fail('Règle non enregistrée pour les messages internes : ' + JSON.stringify(rule));
    const card = await page.locator('.sig-card[data-rule-id="' + rule.id + '"]').innerText();
    for (const expected of ['Courte', 'Tout le personnel', 'Internes seulement', 'Pour les messages vers l\'extérieur']) {
      if (!card.includes(expected)) fail('Carte : « ' + expected + ' » attendu dans ' + card);
    }
    if (!(await page.locator('.sig-card[data-rule-id="' + rule.id + '"].kind-messages').count())) fail('Couleur « messages » attendue');
    await page.screenshot({ path: shots + '/messages-internes-3-cartes.png', fullPage: true });

    // ---------- Moteur : interne → « Courte », extérieur → signature habituelle ----------
    const external = await call('GET', '/api/rules/explain?address=alice.martin@exemple.fr');
    const internal = await call('GET', '/api/rules/explain?address=alice.martin@exemple.fr&messages=internal');
    if (external.templateId === created.id) fail('Vers l\'extérieur, Alice garde sa signature habituelle : ' + external.summary);
    if (internal.templateId !== created.id) fail('Entre collègues, Alice reçoit « Courte » : ' + internal.summary);
    if (!external.internal || external.internal.templateId !== created.id) fail('L\'explication doit signaler la signature des messages internes : ' + JSON.stringify(external.internal));
    // Comptes techniques : « sans signature », même pour les messages internes.
    const robot = await call('GET', '/api/rules/explain?address=noreply@exemple.fr&messages=internal');
    if (robot.templateId) fail('Un compte sans signature le reste pour les messages internes : ' + robot.summary);

    // ---------- Signature de chacun : la ligne « Messages internes » ----------
    await page.goto(base + '#/result');
    await page.waitForSelector('#result-search');
    await page.fill('#result-search', 'alice');
    await page.waitForSelector('#view tbody tr .result-internal >> text=Courte');
    await page.screenshot({ path: shots + '/messages-internes-4-signature-de-chacun.png', fullPage: false });

    // ---------- Envoi aux PC : le paquet porte les domaines et la signature des messages internes ----------
    const review = await call('GET', '/api/publications/review');
    await call('POST', '/api/publish', { reviewToken: review.token });
    await context.close();
  } finally {
    await browser.close();
  }
  if (errors.length) fail('Erreurs JavaScript : ' + errors.join(' | '));
  console.log('Parcours « signature interne / externe » (réglages, formulaire, carte, explication, envoi) : OK');
})().catch((e) => { console.error(e); process.exit(1); });
