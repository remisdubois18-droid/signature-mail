// Parcours « bannière ajoutée sous la signature de chacun » (refonte, chantier R1) dans Chromium (Playwright requis).
// Usage : node tests/e2e/ux-complement.cjs http://127.0.0.1:5092/ <dossier captures>  (console neuve)
// La communication prépare dans l'éditeur une bannière « Noël » ajoutée sous la signature de chacun (la signature
// personnelle est conservée), dépose l'ancien logo à retirer, vérifie l'aperçu (sous un « Exemple de signature
// personnelle »), enregistre, puis la bannière reçoit ses destinataires et part aux PC. La création guidée d'une
// bannière passe par l'assistant « Ajouter une bannière » (#/banniere, chantier principal) : la fenêtre « Créer une
// signature » y renvoie.
const { chromium } = require('playwright');
const zlib = require('zlib');

// Éditeur : la mise en page détaillée (liste des éléments) est repliée ; on l'ouvre comme le ferait un utilisateur.
const openDetail = async (page) => {
  await page.waitForSelector('#tpl-structure-fold > summary');
  if ((await page.getAttribute('#tpl-structure-fold', 'open')) === null) await page.click('#tpl-structure-fold > summary');
  await page.waitForSelector('.block-card');
};
// Le type (signature de l'organisation / ajout sous la signature) est rangé dans « Réglages avancés ».
const openAdvanced = async (page) => {
  await page.waitForSelector('#tpl-advanced > summary');
  if ((await page.getAttribute('#tpl-advanced', 'open')) === null) await page.click('#tpl-advanced > summary');
  await page.waitForSelector('#tpl-placement');
};

function png(width, height, rgb) {
  const table = Array.from({ length: 256 }, (_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0; });
  const crc = (buf) => { let c = 0xffffffff; for (const b of buf) c = table[(c ^ b) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
  const chunk = (type, data) => {
    const body = Buffer.concat([Buffer.from(type, 'ascii'), data]);
    const out = Buffer.alloc(12 + data.length);
    out.writeUInt32BE(data.length, 0); body.copy(out, 4); out.writeUInt32BE(crc(body), 8 + data.length);
    return out;
  };
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(width, 0); ihdr.writeUInt32BE(height, 4); ihdr[8] = 8; ihdr[9] = 2;
  const row = Buffer.concat([Buffer.from([0]), Buffer.alloc(width * 3, Buffer.from(rgb))]);
  const raw = Buffer.concat(Array.from({ length: height }, () => row));
  return Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}

const fail = (message) => { throw new Error(message); };

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  const call = async (method, path, body) => {
    const r = await fetch(new URL(path, base), { method, headers: { 'Content-Type': 'application/json', 'X-SigMgr-Csrf': '1' }, body: body ? JSON.stringify(body) : undefined });
    return { status: r.status, data: await r.json().catch(() => null) };
  };
  const browser = await chromium.launch();
  const page = await (await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'fr-FR' })).newPage();
  const errors = [];
  page.on('pageerror', (e) => errors.push(e.message));
  const previewText = () => page.evaluate(() => {
    const f = document.querySelector('#tpl-preview-box iframe.preview-frame');
    return f && f.contentDocument && f.contentDocument.body ? f.contentDocument.body.textContent : '';
  });

  // « Créer une signature » crée une signature de l'organisation ; pour une bannière, la fenêtre renvoie vers l'assistant.
  await page.goto(base + '#/templates');
  await page.click('#tpl-create');
  await page.waitForSelector('.tpl-create-dialog .tpl-create-other a[href="#/banniere"]:has-text("Ajouter une bannière")');
  if ((await page.locator('.tpl-starter[data-starter="complement"]').count()) !== 0) fail('La bannière sous la signature de chacun n\'est pas une disposition de signature');
  await page.keyboard.press('Escape');

  // Bannière préparée dans l'éditeur (mise en page détaillée) : type « Ajout sous la signature de chacun ».
  await page.goto(base + '#/templates/nouveau?depart=complement&nom=No%C3%ABl%20%C3%A0%20Montval');
  await openAdvanced(page);
  if (!(await page.isChecked('#tpl-placement-AppendToPersonal'))) fail('L\'ajout sous la signature de chacun doit être présélectionné');
  if (!(await page.locator('#tpl-placement .tpl-type.selected').innerText()).includes('La signature personnelle est conservée')) fail('Effet du type non expliqué');
  // Aperçu : la bannière est montrée sous un exemple de signature personnelle (la vraie n'est pas connue de la console).
  await page.waitForFunction(() => {
    const f = document.querySelector('#tpl-preview-box iframe');
    return f && f.contentDocument && f.contentDocument.body && f.contentDocument.body.textContent.includes('Exemple de signature personnelle');
  }, null, { timeout: 8000 });
  await page.waitForSelector('#tpl-preview-box .preview-legend:has-text("un exemple de signature personnelle")');
  // Réglages rapides d'une bannière : la bannière et les images à retirer ; pas de coordonnées (celles de chacun restent).
  if (!(await page.isVisible('#tpl-quick-banner')) || await page.isVisible('#tpl-quick-contacts')) fail('Réglages rapides d\'une bannière');

  // Bannière de Noël et ancien logo à retirer (fichiers du PC).
  await openDetail(page);
  const banner = page.locator('.block-card[data-type="banner"]');
  await banner.locator('.block-toggle').click();
  await banner.locator('input[type="file"]').setInputFiles({ name: 'noel.png', mimeType: 'image/png', buffer: png(500, 160, [20, 24, 40]) });
  await banner.locator('img.thumb').waitFor();
  await banner.locator('input[placeholder^="Ex. : Portes ouvertes"]').fill('Un Noël à Montval — du 4 au 27 décembre');
  await page.locator('#tpl-removed input[type="file"]').setInputFiles({ name: 'ancien-logo.png', mimeType: 'image/png', buffer: png(180, 60, [245, 190, 30]) });
  await page.waitForSelector('#tpl-removed-images img.tpl-removed-thumb');
  // L'image recherchée est montrée précisément, avec ce qui en sera fait ; l'aperçu dit ce qui est conservé.
  if (!(await page.locator('#tpl-removed-images li').innerText()).includes('retirée')) fail('Sort de l\'image recherchée non indiqué');
  await page.waitForSelector('#tpl-preview-box .tpl-removed-legend:has-text("tout le reste est conservé")');
  if (!(await previewText()).includes('Un Noël à Montval')) await page.waitForTimeout(800);
  await page.screenshot({ path: shots + '/ux-complement-editeur.png', fullPage: false });

  // Enregistrer : la bannière est créée (ajout sous la signature, une image à retirer) ; étape suivante : destinataires.
  await page.keyboard.press('Control+s');
  await page.waitForFunction(() => /^#\/templates\/t-/.test(location.hash), null, { timeout: 10000 });
  await page.waitForSelector('#tpl-next:has-text("Bannière « Noël à Montval » créée.") #tpl-assign:has-text("Choisir les destinataires")');
  const id = (await page.evaluate(() => location.hash)).split('/')[2];
  const saved = (await call('GET', '/api/templates/' + id)).data;
  if (saved.placement !== 'AppendToPersonal' || saved.removeImages.length !== 1) fail('Bannière mal enregistrée : ' + JSON.stringify({ placement: saved.placement, removeImages: saved.removeImages }));

  // Passer à « Signature de l'organisation » retire les images à retirer (réservées à l'ajout), puis Annuler rétablit.
  await openAdvanced(page);
  await page.check('#tpl-placement-Replace');
  if (await page.isVisible('#tpl-removed')) fail('Images à retirer visibles pour une signature de l\'organisation');
  if (!(await page.isVisible('#tpl-quick-contacts'))) fail('Coordonnées absentes des réglages rapides d\'une signature de l\'organisation');
  await page.click('#tpl-undo');
  await page.waitForSelector('#tpl-removed-images img.tpl-removed-thumb');
  if (!(await page.isChecked('#tpl-placement-AppendToPersonal'))) fail('Annuler doit rétablir l\'ajout sous la signature');
  // « Toutes les images de leur signature » : la liste des images précises s'efface, la note dit ce qui reste ; décocher la rétablit.
  await page.check('#tpl-remove-all');
  await page.waitForSelector('#tpl-remove-all-note');
  if (await page.locator('#tpl-removed-images').count()) fail('Images précises encore listées avec « toutes les images »');
  await page.uncheck('#tpl-remove-all');
  await page.waitForSelector('#tpl-removed-images img.tpl-removed-thumb');

  // Catalogue : famille « Bannières et images ajoutées sous la signature », sous un exemple de signature personnelle.
  await page.goto(base + '#/templates');
  const card = page.locator('#tpl-famille-bannieres .tpl-card[data-template="' + id + '"]');
  await card.waitFor();
  if (!(await card.locator('.pill.tpl-kind').innerText()).includes('Bannière')) fail('Type de la carte');
  await card.scrollIntoViewIfNeeded();
  await page.waitForFunction((tid) => {
    const f = document.querySelector('.tpl-card[data-template="' + tid + '"] iframe');
    return Boolean(f && f.contentDocument && f.contentDocument.body && f.contentDocument.body.textContent.includes('Exemple de signature personnelle'));
  }, id, { timeout: 8000 });
  await page.screenshot({ path: shots + '/ux-complement-catalogue.png', fullPage: true });

  // Destinataires : une règle d'ajout pour tout le personnel (ce que fait l'assistant). La carte s'ouvre alors dans
  // l'assistant (« Retirer ou remplacer une image », puisqu'elle retire l'ancien logo) ; l'éditeur le rappelle et garde le type « Ajout sous la signature de chacun ».
  const rule = (await call('PUT', '/api/rules/nouvelle', { name: 'Noël à Montval', enabled: true, layer: 'Addition', target: { kind: 'All' }, exclusions: [], action: 'ApplyTemplate', templateId: id, lock: 'Enforced' })).data.rule;
  await page.reload();
  await card.waitFor();
  // Elle retire aussi l'ancien logo : elle s'ouvre dans « Retirer ou remplacer une image », qui montre les deux.
  if ((await card.locator('a.tpl-edit').getAttribute('href')) !== '#/image/' + rule.id) fail('La bannière doit s\'ouvrir dans l\'assistant');
  if (!/(Prévue pour|Reçue par) \d+ personnes/.test(await card.innerText()) || !(await card.innerText()).includes('Prête à envoyer')) fail('Utilisation de la bannière : ' + await card.innerText());
  await page.goto(base + '#/templates/' + id);
  await page.waitForSelector('#tpl-wizard-hint a[href="#/image/' + rule.id + '"]');
  await openAdvanced(page);
  if (!(await page.isDisabled('#tpl-placement-Replace'))) fail('Une bannière qui a ses destinataires reste un ajout sous la signature');

  // Envoi aux PC (décision explicite, hors de cet écran) : la carte n'a plus rien à signaler, l'éditeur dit « Envoyée ».
  if ((await call('POST', '/api/publish', {})).status !== 200) fail('Envoi aux PC');
  const sent = (await call('GET', '/api/templates/overview')).data.find((t) => t.id === id);
  if (sent.state !== 'published' || !(sent.persons > 0)) fail('La bannière n\'est pas partie aux PC : ' + JSON.stringify({ state: sent.state, persons: sent.persons }));
  await page.goto(base + '#/templates');
  await card.waitFor();
  if ((await card.innerText()).includes('Prête à envoyer')) fail('État « Prête à envoyer » après l\'envoi');
  if (!/Reçue par \d+ personnes/.test(await card.innerText())) fail('Utilisation après l\'envoi : ' + await card.innerText());
  await page.goto(base + '#/templates/' + id);
  await page.waitForSelector('.tpl-state:has-text("Envoyée aux PC")');

  // Tablette : rien ne déborde.
  await page.setViewportSize({ width: 820, height: 1180 });
  await page.goto(base + '#/templates/' + id);
  await page.waitForSelector('#tpl-placement', { state: 'attached' });
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  if (overflow > 2) fail('Débordement horizontal sur tablette : ' + overflow + ' px');
  await page.screenshot({ path: shots + '/ux-complement-tablette.png', fullPage: false });

  if (errors.length) fail('Erreurs JavaScript : ' + errors.join(' | '));
  await browser.close();
  console.log('Parcours bannière sous la signature : OK');
})().catch((e) => { console.error(e); process.exit(1); });
