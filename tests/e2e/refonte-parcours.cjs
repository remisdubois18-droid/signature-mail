// Refonte « agir d'abord » (docs/chantiers/REFONTE.md) : les parcours de bout en bout demandés par le commanditaire.
// Usage : node tests/e2e/refonte-parcours.cjs http://127.0.0.1:5092/ <dossier captures>  (console neuve, mode poste)
// 1. Préparer la bannière de Noël, quitter, reprendre le brouillon le lendemain, modifier la date, confirmer l'envoi.
// 2. Remplacer un ancien logo en conservant le texte personnel et les autres images ; puis plusieurs anciens logos
//    différents (selon l'époque des signatures), puis toutes les images, remplacées par deux nouvelles côte à côte.
// 4. Deux collègues (console partagée) : l'un envoie ce qui est prêt, le brouillon gardé pour plus tard par l'autre reste
//    intact ; le bilan montre aussi le changement préparé par le collègue.
// (Le parcours 3, signature d'une personne et PC en retard, est dans refonte-personne.cjs.)
const { chromium } = require('playwright');
const { spawn } = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');
const zlib = require('zlib');
const data = require('./donnees/ux-donnees.cjs');

// La campagne de Noël est placée l'an prochain : une fois la période commencée, le bilan part d'aujourd'hui, donc des
// dates fixes rendraient le parcours faux à partir du 1er décembre.
const AN = new Date().getFullYear() + 1;
const jour = (mmjj) => AN + '-' + mmjj;
const semaine = (mmjj) => new Date(AN + '-' + mmjj + 'T12:00:00').toLocaleDateString('fr-FR', { weekday: 'long' });

function png(width, height, paint) {
  const table = Array.from({ length: 256 }, (_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0; });
  const crc = (buf) => { let c = 0xffffffff; for (const b of buf) c = table[(c ^ b) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
  const chunk = (type, body) => {
    const all = Buffer.concat([Buffer.from(type, 'ascii'), body]);
    const out = Buffer.alloc(12 + body.length);
    out.writeUInt32BE(body.length, 0); all.copy(out, 4); out.writeUInt32BE(crc(all), 8 + body.length);
    return out;
  };
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(width, 0); ihdr.writeUInt32BE(height, 4); ihdr[8] = 8; ihdr[9] = 2;
  const rows = [];
  for (let y = 0; y < height; y++) {
    const row = Buffer.alloc(1 + width * 3);
    for (let x = 0; x < width; x++) paint(x, y).forEach((v, i) => { row[1 + x * 3 + i] = v; });
    rows.push(row);
  }
  return Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(Buffer.concat(rows))), chunk('IEND', Buffer.alloc(0))]);
}

const assert = (ok, message) => { if (!ok) throw new Error(message); };

function watch(page, errors) {
  page.on('pageerror', (e) => errors.push(e.message));
  page.on('console', (m) => { if (m.type() === 'error' && !/Failed to load resource/.test(m.text())) errors.push(m.text()); });
}

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  fs.mkdirSync(shots, { recursive: true });
  const work = fs.mkdtempSync(path.join(os.tmpdir(), 'sigmgr-refonte-'));
  const noel = path.join(work, 'noel.png');
  fs.writeFileSync(noel, png(500, 110, (x, y) => ((Math.floor(x / 25) + Math.floor(y / 25)) % 2 ? [190, 30, 45] : [20, 110, 60])));
  const oldLogo = path.join(work, 'logo-montval.png');
  fs.writeFileSync(oldLogo, png(160, 60, (x, y) => (x < 60 && (x - 30) ** 2 + (y - 30) ** 2 < 500 ? [240, 190, 20] : x > 70 && y > 20 && y < 40 ? [20, 60, 160] : [255, 255, 255])));
  const newLogo = path.join(work, 'logo-montval-2027.png');
  fs.writeFileSync(newLogo, png(180, 60, (x, y) => (x < 60 ? [20, 60, 160] : y > 25 && y < 35 ? [240, 120, 20] : [255, 255, 255])));
  // Logos plus anciens encore (signatures faites à d'autres époques) et un label à ajouter à côté du nouveau logo.
  const logo2010 = path.join(work, 'logo-2010.png');
  fs.writeFileSync(logo2010, png(150, 50, (x, y) => (y < 25 ? [120, 20, 90] : [250, 230, 240])));
  const logo2018 = path.join(work, 'logo-2018.png');
  fs.writeFileSync(logo2018, png(150, 50, (x, y) => ((x >> 3) % 2 ? [30, 140, 120] : [240, 250, 245])));
  const labelPng = path.join(work, 'label.png');
  fs.writeFileSync(labelPng, png(120, 60, (x, y) => ((x - 60) ** 2 + (y - 30) ** 2 < 700 ? [200, 160, 20] : [255, 255, 255])));

  const call = async (method, p, body) => {
    const r = await fetch(new URL(p, base), { method, headers: { 'Content-Type': 'application/json', 'X-SigMgr-Csrf': '1' }, body: body === undefined ? undefined : JSON.stringify(body) });
    return { status: r.status, data: await r.json().catch(() => null) };
  };
  await data.importDirectory(base, 80);
  assert((await call('POST', 'api/publish', {})).status === 200, 'Premier envoi impossible');

  const browser = await chromium.launch();
  const errors = [];
  try {
    // ---------- 1. Bannière de Noël : brouillon, reprise le lendemain, nouvelle date, envoi confirmé ----------
    let context = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'fr-FR' });
    let page = await context.newPage();
    watch(page, errors);
    await page.goto(base + '#/home');
    await page.waitForSelector('#home-banner');
    // Les mots techniques n'apparaissent pas à l'accueil.
    const homeText = await page.locator('#view').innerText();
    for (const word of ['modèle', 'affectation', 'publication', 'Publier']) assert(!homeText.toLowerCase().includes(word.toLowerCase()), 'Mot technique à l\'accueil : ' + word);
    await page.screenshot({ path: shots + '/refonte-1-accueil.png' });
    await page.click('#home-banner');
    await page.waitForSelector('#ban-drop');
    await page.setInputFiles('#ban-drop-file', noel);
    await page.waitForSelector('#ban-name');
    // Dès l'image déposée, elle apparaît sous un exemple de signature.
    await page.waitForSelector('#preview-body iframe');
    await page.fill('#ban-name', 'Noël');
    await page.click('#qui-all');
    await page.click('#quand-period');
    await page.fill('#quand-from', jour('12-01'));
    await page.fill('#quand-until', jour('12-31'));
    await page.waitForFunction(() => (document.getElementById('bilan-sentence') || {}).textContent && document.getElementById('bilan-sentence').textContent.includes('31 décembre'));
    // Les nombres viennent des données réelles.
    const bilan = await call('POST', 'api/ajouts/bilan', { rule: { id: '', name: 'Noël', layer: 'Addition', target: { kind: 'All' }, validFrom: jour('12-01'), validUntil: jour('12-31') }, template: { name: 'Noël', blocks: [{ type: 'spacer', heightPx: 8 }] } });
    const audience = bilan.data.audience;
    assert(audience > 50, 'Public inattendu : ' + audience);
    const sentence = await page.locator('#bilan-sentence').innerText();
    assert(sentence.includes('La bannière « Noël » sera ajoutée sous la signature de ' + audience + ' personnes'), 'Bilan inattendu : ' + sentence);
    assert(sentence.includes('du ' + semaine('12-01') + ' 1er décembre au ' + semaine('12-31') + ' 31 décembre ' + AN + ' inclus'), 'Dates absentes du bilan : ' + sentence);
    assert((await page.locator('#qui-count').innerText()).includes(String(audience)), 'Compteur du public différent du serveur');
    assert(await page.locator('#qui-none').count() === (bilan.data.withoutSignature ? 1 : 0), 'Comptes sans signature mal signalés');
    await page.screenshot({ path: shots + '/refonte-1-assistant.png', fullPage: true });
    await page.click('#assistant-later');
    await page.waitForSelector('#assistant-outcome');
    assert((await page.locator('#assistant-outcome').innerText()).includes('rien n\'a été envoyé aux PC'), 'Message de brouillon inattendu');
    const ruleId = decodeURIComponent(page.url().split('#/banniere/')[1] || '');
    assert(ruleId, 'Adresse du brouillon absente : ' + page.url());
    let status = (await call('GET', 'api/status')).data;
    assert(status.hasUnpublishedChanges === false && status.drafts === 1, 'Un brouillon ne doit rien mettre en attente d\'envoi : ' + JSON.stringify(status));
    // Quitter : un autre écran, puis fermeture du navigateur.
    await page.click('.sidenav [data-view="directory"]');
    await page.waitForFunction(() => location.hash.startsWith('#/directory'));
    await context.close();

    // « Le lendemain » : nouvelle session, l'accueil propose de reprendre.
    context = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'fr-FR' });
    page = await context.newPage();
    watch(page, errors);
    await page.goto(base + '#/home');
    await page.waitForSelector('#home-en-cours .travail[data-rule="' + ruleId + '"]');
    const line = page.locator('#home-en-cours .travail[data-rule="' + ruleId + '"]');
    assert((await line.innerText()).includes('Brouillon'), 'Brouillon non signalé à l\'accueil');
    assert((await line.innerText()).includes(audience + ' personnes'), 'Public absent de la ligne « En cours »');
    await page.screenshot({ path: shots + '/refonte-1-en-cours.png' });
    await line.locator('[data-action="reprendre"]').click();
    await page.waitForSelector('#ban-name');
    assert(await page.inputValue('#ban-name') === 'Noël', 'Nom non repris');
    assert(await page.inputValue('#quand-from') === jour('12-01'), 'Date de début non reprise');
    await page.fill('#quand-from', jour('12-05'));
    await page.waitForFunction((s) => document.getElementById('bilan-sentence').textContent.includes(s), semaine('12-05') + ' 5 décembre');
    await page.click('#assistant-send');
    await page.waitForSelector('.review-dialog');
    const review = await page.locator('.review-dialog').textContent();
    assert(review.includes('Ce que vous venez de préparer') && review.includes('Noël'), 'Bilan d\'envoi sans la bannière : ' + review);
    assert(!review.toLowerCase().includes('publier'), 'Mot « publier » dans le bilan d\'envoi');
    assert(review.includes('Bannière « Noël » ajoutée du 05/12/' + AN + ' au 31/12/' + AN + ' inclus'), 'Période de la bannière absente du bilan d\'envoi');
    await page.screenshot({ path: shots + '/refonte-1-envoi.png' });
    await page.click('#review-publish');
    await page.waitForFunction(() => location.hash.startsWith('#/publications/'), null, { timeout: 20000 });
    const rules = (await call('GET', 'api/rules')).data;
    const noelRules = rules.rules.filter((r) => r.name === 'Noël');
    assert(noelRules.length === 1, 'Doublon de la bannière : ' + noelRules.length);
    assert(rules.states[ruleId] === 'sent' && !noelRules[0].draft && noelRules[0].validFrom === jour('12-05'), 'Bannière non envoyée telle que modifiée');
    const someone = data.people(80)[0].email;
    const during = (await call('GET', 'api/signature?address=' + encodeURIComponent(someone) + '&date=' + jour('12-10'))).data;
    const before = (await call('GET', 'api/signature?address=' + encodeURIComponent(someone) + '&date=' + jour('12-04'))).data;
    const assets = (html) => new Set((html.match(/asset:[0-9a-f]{32}\.png/g) || []));
    const added = [...assets(during.html)].filter((a) => !assets(before.html).has(a));
    assert(added.length === 1, 'Bannière absente pendant la période');
    assert(during.html.includes(data.people(80)[0].name) && !during.complement, 'Signature de l\'organisation non conservée sous la bannière');
    await context.close();

    // ---------- 2. Remplacer un ancien logo (chacun garde sa propre signature) ----------
    const defaut = rules.rules.find((r) => r.id === 'defaut');
    assert((await call('PUT', 'api/rules/defaut', { ...defaut, action: 'KeepPersonal', templateId: null })).status === 200, 'Signature personnelle non réglée');
    context = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'fr-FR' });
    page = await context.newPage();
    watch(page, errors);
    await page.goto(base + '#/home');
    await page.click('#home-image');
    await page.waitForSelector('#old-drop');
    await page.setInputFiles('#old-drop-file', oldLogo);
    await page.waitForSelector('#old-thumb');
    assert((await page.locator('#old-certainty').innerText()).includes('PNG'), 'Certitude de reconnaissance non expliquée');
    assert((await page.locator('#old-keep').innerText()).includes('autres images'), 'Ce qui est conservé n\'est pas dit');
    await page.click('#img-replace-oui');
    await page.waitForSelector('#new-drop');
    await page.setInputFiles('#new-drop-file', newLogo);
    await page.waitForSelector('#new-thumb');
    await page.waitForFunction(() => (document.getElementById('bilan-sentence') || {}).textContent && document.getElementById('bilan-sentence').textContent.includes('nouvelle image'));
    const imageSentence = await page.locator('#bilan-sentence').innerText();
    assert(/L'ancienne image sera retirée de la signature personnelle de \d+ personnes/.test(imageSentence) && imageSentence.includes('Leur texte et leurs autres images sont conservés'), 'Bilan du remplacement : ' + imageSentence);
    assert(await page.locator('.before-after iframe').count() === 2, 'Avant / après absent');
    await page.screenshot({ path: shots + '/refonte-2-image.png', fullPage: true });
    await page.click('#assistant-send');
    await page.waitForSelector('.review-dialog');
    await page.click('#review-publish');
    await page.waitForFunction(() => location.hash.startsWith('#/publications/'), null, { timeout: 20000 });
    const replaced = (await call('GET', 'api/signature?address=' + encodeURIComponent(someone))).data;
    assert(replaced.complement === true && (replaced.removeImages || []).length === 1, 'Ancien logo non demandé au retrait : ' + JSON.stringify(replaced.removeImages));
    assert(/asset:[0-9a-f]{32}\.png/.test(replaced.html), 'Nouvelle image absente');
    await context.close();

    // ---------- 2 bis. Plusieurs anciens logos différents, puis toutes les images, deux nouvelles images côte à côte ----------
    context = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'fr-FR' });
    page = await context.newPage();
    watch(page, errors);
    await page.goto(base + '#/image');
    await page.waitForSelector('#old-drop');
    // Deux anciens logos déposés ensemble, un troisième ensuite.
    await page.setInputFiles('#old-drop-file', [oldLogo, logo2010]);
    await page.waitForSelector('#old-thumb-2');
    await page.setInputFiles('#old-drop-file', logo2018);
    await page.waitForSelector('#old-thumb-3');
    assert(await page.inputValue('#img-name') === 'Retrait des anciens logos', 'Nom proposé pour plusieurs logos : ' + await page.inputValue('#img-name'));
    assert((await page.locator('#old-keep').innerText()).includes('l\'une de celles-ci'), 'Ce qui est conservé (plusieurs images) n\'est pas dit');
    await page.waitForFunction(() => /Les 3 anciennes images seront retirées/.test((document.getElementById('bilan-sentence') || {}).textContent || ''));
    // L'une n'est plus cherchée.
    await page.click('#old-remove-3');
    await page.waitForFunction(() => /Les 2 anciennes images seront retirées/.test((document.getElementById('bilan-sentence') || {}).textContent || ''));
    await page.screenshot({ path: shots + '/refonte-2b-plusieurs-logos.png', fullPage: true });

    // Toutes les images : le choix précis disparaît, l'avertissement dit ce qui part et ce qui reste.
    await page.click('#img-which-all');
    await page.waitForSelector('#old-all');
    assert(await page.locator('#old-drop').count() === 0, 'Le dépôt d\'image précise reste affiché');
    assert((await page.locator('#old-all').innerText()).includes('photo'), 'Avertissement « toutes les images » incomplet');
    assert((await page.locator('#old-keep').innerText()).includes('texte'), 'Texte conservé non dit');
    await page.click('#img-replace-oui');
    await page.waitForSelector('#new-drop');
    // Deux nouvelles images d'un coup, puis côte à côte.
    await page.setInputFiles('#new-drop-file', [newLogo, labelPng]);
    await page.waitForSelector('#new-thumb-2');
    await page.click('#new-layout-row');
    assert(await page.inputValue('#img-name') === 'Nouvelle image à la place des anciennes', 'Nom proposé (toutes les images) : ' + await page.inputValue('#img-name'));
    await page.waitForFunction(() => /Toutes les images seront retirées/.test((document.getElementById('bilan-sentence') || {}).textContent || '')
      && /Les 2 nouvelles images s'ajouteront dessous/.test(document.getElementById('bilan-sentence').textContent));
    assert((await page.locator('#bilan-list').innerText()).includes('2 nouvelles images ajoutées dessous, côte à côte'), 'Bilan : disposition absente');
    assert(await page.locator('.before-after iframe').count() === 2, 'Avant / après absent (toutes les images)');
    await page.screenshot({ path: shots + '/refonte-2b-toutes-les-images.png', fullPage: true });
    await page.click('#assistant-send');
    await page.waitForSelector('.review-dialog');
    await page.click('#review-publish');
    await page.waitForFunction(() => location.hash.startsWith('#/publications/'), null, { timeout: 20000 });
    const all = (await call('GET', 'api/signature?address=' + encodeURIComponent(someone))).data;
    assert(all.complement === true && all.removeAllImages === true, 'Retrait de toutes les images non demandé aux PC : ' + JSON.stringify({ c: all.complement, a: all.removeAllImages }));
    const newAssets = new Set(all.html.match(/asset:[0-9a-f]{32}\.png/g) || []);
    assert(newAssets.size >= 2 && /<table/i.test(all.html), 'Deux nouvelles images côte à côte attendues : ' + newAssets.size);
    // À la reprise, l'assistant retrouve « toutes les images » et les deux images côte à côte.
    const travaux = (await call('GET', 'api/travaux')).data;
    const allLine = JSON.stringify(travaux).includes('"kind":"image"');
    assert(allLine, 'Le retrait d\'images n\'est pas reconnu comme tel');
    const allRule = (await call('GET', 'api/rules')).data.rules.find((r) => r.name === 'Nouvelle image à la place des anciennes');
    await page.goto(base + '#/banniere/' + encodeURIComponent(allRule.id));
    await page.waitForFunction(() => location.hash.startsWith('#/image/'));
    await page.waitForSelector('#old-all');
    assert(await page.isChecked('#img-which-all') && await page.isChecked('#new-layout-row'), 'Choix non repris');
    assert(await page.locator('#new-images > li').count() === 2, 'Images non reprises');
    await context.close();
  } finally {
    await browser.close().catch(() => {});
  }

  // ---------- 4. Deux collègues, console partagée ----------
  const dll = process.env.SIGMGR_SERVER_DLL || path.resolve(__dirname, '../../src/server/SigMgr.Server/bin/Release/net10.0/SignatureManager.dll');
  assert(fs.existsSync(dll), 'SignatureManager.dll introuvable : ' + dll);
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'sigmgr-refonte-serveur-'));
  const port = 5400 + Math.floor(Math.random() * 400);
  const server = spawn('dotnet', [dll, '--serveur', '--port', String(port), '--donnees', root], { stdio: ['ignore', 'pipe', 'pipe'] });
  let serverLog = '';
  server.stdout.on('data', (d) => { serverLog += d; });
  server.stderr.on('data', (d) => { serverLog += d; });
  const url = 'https://127.0.0.1:' + port + '/';
  const browser2 = await chromium.launch();
  try {
    for (let i = 0; i < 120; i++) {
      try { const r = await fetch(url + 'api/session'); if (r.ok) break; } catch { /* démarrage */ }
      await new Promise((r) => setTimeout(r, 500));
    }
    const ctxA = await browser2.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1440, height: 900 }, locale: 'fr-FR' });
    const alice = await ctxA.newPage();
    watch(alice, errors);
    await alice.goto(url);
    await alice.waitForSelector('.login-screen #setup-code');
    const code = fs.readFileSync(path.join(root, 'code-premier-compte.txt'), 'utf8').trim().split(/\r?\n/).pop().trim();
    await alice.fill('#setup-code', code);
    await alice.fill('#setup-name', 'Alice Martin');
    await alice.fill('#setup-login', 'alice');
    await alice.fill('#setup-password', 'une phrase de passe solide');
    await alice.fill('#setup-confirm', 'une phrase de passe solide');
    await alice.click('.login-screen button[type="submit"]');
    await alice.waitForSelector('#home-banner');
    const apiAs = (page) => async (method, p, body) => page.evaluate(async ([m, pp, b]) => {
      const s = await (await fetch('/api/session')).json();
      const r = await fetch(pp, { method: m, headers: { 'Content-Type': 'application/json', 'X-SigMgr-Csrf': s.csrf }, body: b === null ? undefined : JSON.stringify(b) });
      return { status: r.status, data: await r.json().catch(() => null) };
    }, [method, p, body === undefined ? null : body]);
    const asAlice = apiAs(alice);
    assert((await asAlice('POST', '/api/admins', { login: 'bruno', displayName: 'Bruno Leroy', password: 'le soleil se lève tôt' })).status === 200, 'Compte de Bruno non créé');
    assert((await asAlice('POST', '/api/publish', {})).status === 200, 'Premier envoi (console partagée) impossible');

    const ctxB = await browser2.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1440, height: 900 }, locale: 'fr-FR' });
    const bruno = await ctxB.newPage();
    watch(bruno, errors);
    await bruno.goto(url);
    await bruno.waitForSelector('.login-screen #login-user');
    await bruno.fill('#login-user', 'bruno');
    await bruno.fill('#login-password', 'le soleil se lève tôt');
    await bruno.click('.login-screen button[type="submit"]');
    await bruno.waitForSelector('#home-banner');
    // Bruno prépare la bannière de Noël et la garde pour plus tard.
    await bruno.click('#home-banner');
    await bruno.setInputFiles('#ban-drop-file', noel);
    await bruno.waitForSelector('#ban-name');
    await bruno.fill('#ban-name', 'Noël');
    await bruno.click('#quand-period');
    await bruno.fill('#quand-from', jour('12-01'));
    await bruno.fill('#quand-until', jour('12-31'));
    await bruno.waitForSelector('#bilan-sentence');
    await bruno.click('#assistant-later');
    await bruno.waitForSelector('#assistant-outcome');
    const draftId = decodeURIComponent(bruno.url().split('#/banniere/')[1] || '');
    // Bruno prépare aussi un changement prêt (une affectation modifiée).
    const asBruno = apiAs(bruno);
    const ventes = (await asBruno('GET', '/api/rules')).data.rules.find((r) => r.id === 'ventes');
    assert((await asBruno('PUT', '/api/rules/ventes', { ...ventes, templateId: 'classique' })).status === 200, 'Changement de Bruno non enregistré');

    // Alice change le standard dans les Réglages, puis envoie ce qui est prêt.
    await alice.click('.sidenav [data-view="settings"]');
    await alice.waitForSelector('[data-default="telephone"]');
    await alice.fill('[data-default="telephone"]', '+33 2 38 00 00 00');
    await alice.click('#settings-save');
    await alice.waitForFunction(() => document.getElementById('status-line').textContent.includes('prêt'));
    await alice.click('#publish-button');
    await alice.waitForSelector('.review-dialog #review-also');
    await alice.waitForTimeout(400);
    const aliceReview = await alice.locator('.review-dialog').innerText();
    assert(aliceReview.includes('Cette diffusion comprend aussi') && aliceReview.includes('préparé par Bruno Leroy'), 'Changement du collègue non signalé : ' + aliceReview);
    assert(aliceReview.includes('Gardés pour plus tard — ne partiront pas') && aliceReview.includes('Noël') && aliceReview.includes('de Bruno Leroy'), 'Brouillon de Bruno non listé à part');
    assert((await alice.locator('#review-publish').innerText()).includes('Envoyer tous les changements listés'), 'Bouton d\'envoi non explicite');
    await alice.screenshot({ path: shots + '/refonte-4-bilan-alice.png' });
    await alice.click('#review-publish');
    await alice.waitForFunction(() => location.hash.startsWith('#/publications/'), null, { timeout: 20000 });

    // Le brouillon de Bruno est intact, toujours à reprendre depuis son accueil.
    const kept = (await asBruno('GET', '/api/ajouts/' + encodeURIComponent(draftId))).data;
    assert(kept.rule.draft === true && kept.rule.validFrom === jour('12-01') && kept.rule.validUntil === jour('12-31') && kept.template.name === 'Noël', 'Brouillon de Bruno modifié : ' + JSON.stringify(kept.rule));
    assert(kept.stamp.by === 'Bruno Leroy', 'Auteur du brouillon perdu');
    await bruno.goto(url + '#/home');
    await bruno.waitForSelector('#home-en-cours .travail[data-rule="' + draftId + '"] [data-action="reprendre"]');
    await bruno.screenshot({ path: shots + '/refonte-4-brouillon-bruno.png' });
    const status2 = (await asAlice('GET', '/api/status')).data;
    assert(status2.hasUnpublishedChanges === false && status2.drafts === 1, 'État après envoi inattendu : ' + JSON.stringify(status2));
  } catch (e) {
    console.log(serverLog.slice(-2000));
    throw e;
  } finally {
    await browser2.close().catch(() => {});
    server.kill();
  }

  assert(!errors.length, 'Erreurs JavaScript : ' + errors.join(' | '));
  console.log('Parcours refonte (Noël repris et envoyé, logo remplacé, deux collègues) : OK');
})().catch((e) => { console.error(e); process.exit(1); });
