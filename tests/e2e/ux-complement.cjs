// Parcours « complément sous la signature de chacun » (demande du 2026-11-20) dans Chromium (Playwright requis).
// Usage : node tests/e2e/ux-complement.cjs http://127.0.0.1:5092/ <dossier captures>  (console neuve)
// La communication crée une bannière « Noël » ajoutée sous la signature que chaque personne a écrite dans Outlook, dépose
// l'ancien logo à retirer, vérifie l'aperçu (place de la signature personnelle), enregistre, affecte et publie.
const { chromium } = require('playwright');
const zlib = require('zlib');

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

  // Création à partir du point de départ « Bannière sous la signature de chacun ».
  await page.goto(base + '#/templates');
  await page.click('#tpl-create');
  await page.waitForSelector('.tpl-starter[data-starter="complement"]');
  await page.check('.tpl-starter-radio[value="complement"]');
  await page.fill('#tpl-create-name', 'Noël à Montval');
  await page.keyboard.press('Enter');
  await page.waitForSelector('#tpl-placement');
  if (!(await page.isChecked('#tpl-placement-AppendToPersonal'))) fail('Le complément doit être présélectionné');
  // Aperçu : la place de la signature personnelle est montrée au-dessus de la bannière.
  await page.waitForFunction(() => {
    const f = document.querySelector('#tpl-preview-box iframe');
    return f && f.contentDocument && f.contentDocument.body && f.contentDocument.body.innerText.includes('dans Outlook');
  }, null, { timeout: 8000 });

  // Bannière de Noël et ancien logo à retirer (fichiers du PC).
  const banner = page.locator('.block-card[data-type="banner"]');
  await banner.locator('.block-toggle').click();
  await banner.locator('input[type="file"]').setInputFiles({ name: 'noel.png', mimeType: 'image/png', buffer: png(500, 160, [20, 24, 40]) });
  await banner.locator('img.thumb').waitFor();
  await banner.locator('input[placeholder^="Ex. : Portes ouvertes"]').fill('Un Noël à Montval — du 4 au 27 décembre');
  await page.locator('#tpl-removed input[type="file"]').setInputFiles({ name: 'ancien-logo.png', mimeType: 'image/png', buffer: png(180, 60, [245, 190, 30]) });
  await page.waitForSelector('#tpl-removed-images img.tpl-removed-thumb');
  await page.waitForTimeout(500);
  await page.screenshot({ path: shots + '/ux-complement-editeur.png', fullPage: false });

  // Enregistrer : le modèle est un complément avec une image à retirer.
  await page.keyboard.press('Control+s');
  await page.waitForFunction(() => /^#\/templates\/t-/.test(location.hash), null, { timeout: 10000 });
  const id = (await page.evaluate(() => location.hash)).split('/')[2];
  const saved = (await call('GET', '/api/templates/' + id)).data;
  if (saved.placement !== 'AppendToPersonal' || saved.removeImages.length !== 1) fail('Complément mal enregistré : ' + JSON.stringify({ placement: saved.placement, removeImages: saved.removeImages }));

  // Revenir à « Signature complète » retire les images à retirer (réservées au complément), puis Annuler rétablit.
  await page.check('#tpl-placement-Replace');
  if (await page.isVisible('#tpl-removed')) fail('Images à retirer visibles pour une signature complète');
  await page.click('#tpl-undo');
  await page.waitForSelector('#tpl-removed-images img.tpl-removed-thumb');
  if (!(await page.isChecked('#tpl-placement-AppendToPersonal'))) fail('Annuler doit rétablir le complément');

  // Catalogue : badge « Complément ».
  await page.goto(base + '#/templates');
  await page.waitForSelector('.tpl-card[data-template="' + id + '"] .pill:has-text("Complément")');
  await page.screenshot({ path: shots + '/ux-complement-catalogue.png', fullPage: true });

  // Affecter à tout le monde (API) et publier : la publication contient le complément et l'image à retirer.
  const rules = (await call('GET', '/api/rules')).data.rules;
  rules.find((r) => r.target.kind === 'All').templateId = id;
  if ((await call('PUT', '/api/rules', rules)).status !== 200) fail('Affectation');
  await page.click('#publish-button');
  await page.click('#review-publish');
  await page.waitForSelector('#publication-summary >> text=Version 1 publiée', { timeout: 10000 });

  // Tablette : rien ne déborde.
  await page.setViewportSize({ width: 820, height: 1180 });
  await page.goto(base + '#/templates/' + id);
  await page.waitForSelector('#tpl-placement');
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  if (overflow > 2) fail('Débordement horizontal sur tablette : ' + overflow + ' px');
  await page.screenshot({ path: shots + '/ux-complement-tablette.png', fullPage: false });

  if (errors.length) fail('Erreurs JavaScript : ' + errors.join(' | '));
  await browser.close();
  console.log('Parcours complément : OK');
})().catch((e) => { console.error(e); process.exit(1); });
