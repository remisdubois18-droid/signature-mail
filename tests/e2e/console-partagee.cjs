// Parcours Chromium du chantier « console partagée » (Playwright requis).
// Usage : node tests/e2e/console-partagee.cjs <url d'une console en mode poste> <dossier captures>
// 1. Mode poste (console fournie) : inchangé — pas de connexion, pas d'écran Administration.
// 2. Mode serveur : le script lance lui-même une console « --serveur » (HTTPS, certificat auto-signé) avec
//    SignatureManager.dll (variable SIGMGR_SERVER_DLL, fournie par tools/console-e2e.sh, sinon sortie Release du projet).
const { chromium } = require('playwright');
const { spawn } = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');
const https = require('https');

function assert(condition, message) { if (!condition) throw new Error(message); }

function waitForHttps(url, timeoutMs) {
  const deadline = Date.now() + timeoutMs;
  return new Promise((resolve, reject) => {
    const attempt = () => {
      const req = https.get(url, { rejectUnauthorized: false }, (res) => { res.resume(); resolve(); });
      req.on('error', () => { if (Date.now() > deadline) reject(new Error('console serveur injoignable : ' + url)); else setTimeout(attempt, 400); });
    };
    attempt();
  });
}

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  const browser = await chromium.launch();
  const errors = [];
  const watch = (page) => {
    page.on('pageerror', (e) => errors.push(e.message));
    // Les refus attendus (401, 403, 423) apparaissent comme « Failed to load resource » : seuls les autres messages comptent.
    page.on('console', (m) => { if (m.type() === 'error' && !m.text().startsWith('Failed to load resource')) errors.push(m.text()); });
  };

  // ---------- 1. mode poste : rien ne change ----------
  const poste = await browser.newPage({ viewport: { width: 1360, height: 900 } });
  watch(poste);
  await poste.goto(base + '#/result'); // l'accueil est le tableau de bord (coque commune)
  await poste.waitForSelector('tbody tr');
  assert(await poste.locator('.login-screen').count() === 0, 'Mode poste : écran de connexion inattendu');
  assert((await poste.locator('#mode-badge').innerText()).trim() === 'Mode poste', 'Mode poste : badge modifié');
  assert(await poste.locator('[data-view="admins"]').count() === 0, 'Mode poste : menu Administration inattendu');
  assert(await poste.locator('#logout-button').count() === 0, 'Mode poste : bouton de déconnexion inattendu');
  await poste.goto(base + '#/admins');
  await poste.waitForSelector('text=mode poste');
  // Une modification fonctionne toujours avec le jeton « 1 ».
  await poste.goto(base + '#/result'); // l'accueil est le tableau de bord (coque commune)
  await poste.waitForSelector('tbody tr');
  await poste.click('#publish-button');
  await poste.click("#review-publish"); // bilan avant l'envoi aux PC (coque commune)
  await poste.waitForFunction(() => location.hash.startsWith('#/publications'), null, { timeout: 15000 });
  await poste.close();

  // ---------- 2. mode serveur ----------
  const dll = process.env.SIGMGR_SERVER_DLL || path.resolve(__dirname, '../../src/server/SigMgr.Server/bin/Release/net10.0/SignatureManager.dll');
  assert(fs.existsSync(dll), 'SignatureManager.dll introuvable : ' + dll);
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'sigmgr-e2e-serveur-'));
  const port = 5400 + Math.floor(Math.random() * 400);
  const server = spawn('dotnet', [dll, '--serveur', '--port', String(port), '--donnees', root], { stdio: ['ignore', 'pipe', 'pipe'] });
  let serverLog = '';
  server.stdout.on('data', (d) => { serverLog += d; });
  server.stderr.on('data', (d) => { serverLog += d; });
  const url = 'https://127.0.0.1:' + port + '/';
  try {
    await waitForHttps(url + 'api/session', 60000);
    const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1360, height: 900 } });
    const page = await context.newPage();
    watch(page);

    // Premier lancement : création du premier compte avec le code d'installation.
    await page.goto(url);
    await page.waitForSelector('.login-screen #setup-code');
    await page.screenshot({ path: shots + '/console-partagee-premier-compte.png' });
    const code = fs.readFileSync(path.join(root, 'code-premier-compte.txt'), 'utf8').trim().split(/\r?\n/).pop().trim();
    await page.fill('#setup-code', 'AAAA-BBBB-CCCC');
    await page.fill('#setup-name', 'Alice Admin');
    await page.fill('#setup-login', 'alice');
    await page.fill('#setup-password', 'une phrase de passe solide');
    await page.fill('#setup-confirm', 'une phrase de passe solide');
    await page.click('.login-screen button[type="submit"]');
    await page.waitForSelector('.login-error:has-text("Code d\'installation incorrect")');
    await page.fill('#setup-code', code.toLowerCase());
    await page.click('.login-screen button[type="submit"]');
    await page.waitForSelector('#view .page-head, #view h1');
    assert(await page.locator('.login-screen').count() === 0, 'Écran de connexion encore affiché après la création du compte');
    assert((await page.locator('#mode-badge').innerText()).trim() === 'Console partagée', 'Badge « Console partagée » absent');
    assert((await page.locator('.user-chip').innerText()).includes('Alice Admin'), 'Nom de l\'administrateur absent');
    assert(!fs.existsSync(path.join(root, 'code-premier-compte.txt')), 'Code du premier compte non supprimé');

    // Modification protégée par le jeton de la session : publication.
    await page.click('#publish-button');
    await page.click("#review-publish"); // bilan avant l'envoi aux PC (coque commune)
    await page.waitForFunction(() => location.hash.startsWith('#/publications'), null, { timeout: 15000 });

    // Écran Administration : commande d'installation de l'agent prête à copier.
    await page.click('[data-view="admins"]');
    await page.waitForSelector('#enroll-command');
    const command = await page.locator('#enroll-command').innerText();
    const thumbprint = (await page.locator('#cert-thumbprint').innerText()).trim();
    assert(/^([0-9A-F]{2}:){31}[0-9A-F]{2}$/.test(thumbprint), 'Empreinte mal formée : ' + thumbprint);
    // Console ouverte par 127.0.0.1 : l'adresse proposée aux postes est le nom de la machine (joignable par le réseau).
    assert(new RegExp('^SignatureManagerAgent\\.exe --installer --console https://[^ /:]+:' + port + ' --cle ').test(command), 'Commande inattendue : ' + command);
    assert(!command.includes('127.0.0.1'), 'Adresse locale proposée aux postes : ' + command);
    assert(command.endsWith('--empreinte ' + thumbprint), 'Empreinte absente de la commande : ' + command);
    assert(/--cle ([A-HJ-NP-Z2-9]{4}-){5}[A-HJ-NP-Z2-9]{4} /.test(command), 'Clé d\'enrôlement absente : ' + command);
    await page.fill('#enroll-url', 'https://signatures.exemple.local:5443/');
    assert((await page.locator('#enroll-command').innerText()).includes('--console https://signatures.exemple.local:5443 --cle'), 'Adresse modifiée non reprise');
    await page.screenshot({ path: shots + '/console-partagee-administration.png', fullPage: true });

    // Clé limitée dans le temps ; nouvelle clé valable 7 jours (double clic de confirmation).
    assert((await page.locator('#enroll-validity').innerText()).includes('valable jusqu'), 'Date limite de la clé non affichée');
    const oldKey = command.match(/--cle (\S+)/)[1];
    await page.selectOption('#enroll-days', '7');
    await page.click('#admin-enrollment button:has-text("Changer la clé")');
    await page.click('#admin-enrollment button:has-text("Confirmer : nouvelle clé")');
    await page.waitForFunction((k) => { const c = document.getElementById('enroll-command'); return c && !c.textContent.includes(k); }, oldKey, { timeout: 8000 });

    // Ajouter un administrateur.
    await page.fill('#new-admin-name', 'Bruno');
    await page.fill('#new-admin-login', 'bruno');
    await page.fill('#new-admin-password', 'court');
    await page.click('#admin-add button[type="submit"]');
    await page.waitForSelector('#toast:has-text("12 caractères")');
    await page.fill('#new-admin-password', 'le soleil se lève tôt');
    await page.click('#admin-add button[type="submit"]');
    await page.waitForSelector('tr[data-login="bruno"]');

    // Sauvegarde à la demande.
    const before = await page.locator('#admin-backups tbody tr').count();
    await page.click('#backup-now');
    await page.waitForFunction((n) => document.querySelectorAll('#admin-backups tbody tr').length > n, before, { timeout: 10000 });
    assert(await page.locator('#admin-journal td:has-text("Premier compte créé")').count() > 0, 'Journal de sécurité incomplet');

    // Déconnexion, puis blocage de Bruno après 5 essais.
    await page.click('#logout-button');
    await page.waitForSelector('.login-screen #login-user');
    for (let i = 0; i < 5; i++) {
      await page.fill('#login-user', 'bruno');
      await page.fill('#login-password', 'mauvais ' + i);
      const [response] = await Promise.all([
        page.waitForResponse((r) => r.url().endsWith('/api/session/login')),
        page.click('.login-screen button[type="submit"]'),
      ]);
      assert(response.status() === (i < 4 ? 401 : 423), 'Essai ' + (i + 1) + ' : statut ' + response.status());
    }
    await page.fill('#login-password', 'le soleil se lève tôt');
    await page.click('.login-screen button[type="submit"]');
    await page.waitForSelector('.login-error:has-text("bloqué")');
    await page.screenshot({ path: shots + '/console-partagee-compte-bloque.png' });

    // Alice débloque Bruno ; Bruno se connecte.
    await page.fill('#login-user', 'alice');
    await page.fill('#login-password', 'une phrase de passe solide');
    await page.click('.login-screen button[type="submit"]');
    await page.waitForSelector('#logout-button');
    await page.goto(url + '#/admins');
    await page.click('tr[data-login="bruno"] button:has-text("Débloquer")');
    await page.waitForSelector('tr[data-login="bruno"] .pill.ok');

    // Session expirée (cookie perdu) : l'écran de connexion revient au prochain échange.
    await context.clearCookies();
    await page.click('.nav-item[data-view="templates"]');
    await page.waitForSelector('.login-screen:has-text("expiré")');
    await page.fill('#login-user', 'bruno');
    await page.fill('#login-password', 'le soleil se lève tôt');
    await page.click('.login-screen button[type="submit"]');
    await page.waitForSelector('.user-chip:has-text("Bruno")');
    await page.waitForSelector('.block-card, tbody tr, .card');

    // Petit écran : l'écran Administration reste lisible (pas de défilement horizontal de la page).
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto(url + '#/admins');
    await page.waitForSelector('#enroll-command');
    // Le menu latéral (coque commune, chantier F) n'est pas mesuré ici : seul le contenu de l'écran Administration compte.
    const overflow = await page.evaluate(() => {
      const w = document.documentElement.clientWidth;
      return Math.max(0, ...[...document.querySelectorAll('.admin-page, .admin-page *')].filter((e) => !e.closest('.table-wrap') || e.classList.contains('table-wrap'))
        .map((e) => Math.round(e.getBoundingClientRect().right - w)));
    });
    await page.screenshot({ path: shots + '/console-partagee-telephone.png', fullPage: true });
    assert(overflow <= 1, 'Écran Administration plus large que le téléphone : ' + overflow + ' px');
    await context.close();
  } catch (e) {
    console.error(serverLog.slice(-2000));
    throw e;
  } finally {
    server.kill();
    fs.rmSync(root, { recursive: true, force: true });
  }

  await browser.close();
  if (errors.length) throw new Error('Erreurs JavaScript : ' + errors.join(' | '));
  console.log('Console partagée : mode poste inchangé, mode serveur OK');
})().catch((e) => { console.error(e); process.exit(1); });
