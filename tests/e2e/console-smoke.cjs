// Parcours de fumée de la console dans Chromium (Playwright requis).
// Usage : lancer le serveur (dotnet run --project src/server/SigMgr.Server -- --port 5092 --no-browser --workspace <tmp>),
// puis : node tests/e2e/console-smoke.cjs http://127.0.0.1:5092/ <dossier captures>
const { chromium } = require('playwright');

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1360, height: 900 } });
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(e.message));

  await page.goto(base);
  await page.waitForSelector('tbody tr');
  await page.screenshot({ path: shots + '/console-resultat.png', fullPage: true });

  await page.goto(base + '#/templates/classique');
  await page.waitForSelector('.block-card');
  await page.selectOption('select:has(option[value="text"])', 'text');
  await page.waitForTimeout(900);
  const preview = await page.frameLocator('iframe.preview-frame').locator('body').innerText();
  if (!preview.includes('Votre texte')) throw new Error('Aperçu non mis à jour');

  // Tester la passerelle : moteur réel de la passerelle exécuté par la console.
  await page.goto(base + '#/simulator');
  const verdict = async (expected) => {
    await page.waitForFunction((t) => (document.querySelector('.verdict .pill') || {}).textContent === t, expected, { timeout: 8000 });
  };
  await verdict('Signature ajoutée');
  const received = await page.frameLocator('iframe[title="Message reçu"]').locator('body').innerText();
  if (!received.includes('Alice Martin') || !received.includes('Monsieur Durand')) throw new Error('Message reçu incomplet : ' + received.slice(0, 200));
  await page.screenshot({ path: shots + '/console-tester-passerelle.png', fullPage: true });
  await page.check('input[name="sim-scenario"][value="modified"]');
  await verdict('Signature rétablie');
  await page.check('input[name="sim-scenario"][value="protected"]');
  await verdict('Message protégé, non modifié');
  await page.check('input[name="sim-scenario"][value="new"]');
  await page.selectOption('#sim-sender', 'noreply@exemple.fr');
  await verdict('Transmis sans signature');
  await page.selectOption('#sim-sender', 'bruno.leroy@exemple.fr');
  await page.selectOption('#sim-format', 'text');
  await verdict('Signature ajoutée');
  const text = await page.locator('.mail-text').last().innerText();
  if (!text.includes('Bruno Leroy')) throw new Error('Version texte sans signature');

  await page.goto(base + '#/rules');
  await page.waitForSelector('tbody tr');
  await page.click('#publish-button');
  await page.waitForSelector('text=Version 1 publiée', { timeout: 5000 });
  await page.waitForSelector('a.button-link');
  const [download] = await Promise.all([page.waitForEvent('download'), page.click('a.button-link')]);
  if (download.suggestedFilename() !== 'sigmgr-kit-passerelle-v1.zip') throw new Error('Kit : nom inattendu ' + download.suggestedFilename());
  await page.screenshot({ path: shots + '/console-publications.png', fullPage: true });

  await browser.close();
  if (errors.length) throw new Error('Erreurs console : ' + errors.join(' | '));
  console.log('Parcours console : OK');
})().catch((e) => { console.error(e); process.exit(1); });
