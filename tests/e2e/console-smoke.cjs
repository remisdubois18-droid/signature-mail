// Parcours de fumée de la console dans Chromium (Playwright requis, non exécuté en CI pour l'instant).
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

  await page.goto(base + '#/rules');
  await page.waitForSelector('tbody tr');
  await page.click('#publish-button');
  await page.waitForSelector('text=Version 1 publiée', { timeout: 5000 });

  await browser.close();
  if (errors.length) throw new Error('Erreurs console : ' + errors.join(' | '));
  console.log('Parcours console : OK');
})().catch((e) => { console.error(e); process.exit(1); });
