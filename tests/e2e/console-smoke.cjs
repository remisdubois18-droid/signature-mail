// Parcours de fumée de la console dans Chromium (Playwright requis).
// Usage : lancer le serveur (dotnet run --project src/server/SigMgr.Server -- --port 5092 --no-browser --workspace <tmp>),
// puis : node tests/e2e/console-smoke.cjs http://127.0.0.1:5092/ <dossier captures>
const { chromium } = require('playwright');
const zlib = require('zlib');

// Éditeur : la mise en page détaillée (liste des éléments) est repliée ; on l'ouvre comme le ferait un utilisateur.
const openDetail = async (page) => {
  await page.waitForSelector('#tpl-structure-fold > summary');
  if ((await page.getAttribute('#tpl-structure-fold', 'open')) === null) await page.click('#tpl-structure-fold > summary');
  await page.waitForSelector('.block-card');
};

// PNG uni (bleu) de la taille voulue : un vrai fichier que le navigateur sait afficher.
function png(width, height) {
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
  const row = Buffer.concat([Buffer.from([0]), Buffer.alloc(width * 3, Buffer.from([11, 83, 148]))]);
  const raw = Buffer.concat(Array.from({ length: height }, () => row));
  return Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk('IHDR', ihdr), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1360, height: 900 } });
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(e.message));

  await page.goto(base + '#/result'); // l'accueil est « Que souhaitez-vous faire ? »
  await page.waitForSelector('tbody tr');
  await page.screenshot({ path: shots + '/console-resultat.png', fullPage: true });

  await page.goto(base + '#/templates/classique');
  await openDetail(page);
  await page.click('#tpl-add-block'); // « Ajouter un bloc » ouvre la liste des blocs (chantier S1)
  await page.click('button[data-add="text"]');
  await page.waitForTimeout(900);
  const preview = await page.frameLocator('iframe.preview-frame').locator('body').innerText();
  if (!preview.includes('Votre texte')) throw new Error('Aperçu non mis à jour');
  // Annuler l'ajout (Ctrl+Z) : rien à enregistrer, on peut quitter l'éditeur sans question (chantier UX 2).
  await page.keyboard.press('Control+z');
  await page.waitForSelector('#tpl-dirty', { state: 'hidden' });

  // Raccourci « Tester avec cette personne » depuis Qui reçoit quoi.
  await page.goto(base + '#/result'); // l'accueil est « Que souhaitez-vous faire ? »
  await page.waitForSelector('tbody tr');
  await page.locator('tbody tr', { hasText: 'Bruno Leroy' }).click();
  await page.click('a:has-text("Tester avec cette personne")');
  await page.waitForFunction(() => (document.getElementById('sim-sender') || {}).value === 'bruno.leroy@exemple.fr', null, { timeout: 8000 });

  // Tester la passerelle : moteur réel de la passerelle exécuté par la console.
  await page.goto(base + '#/simulator');
  const verdict = async (expected) => {
    try {
      await page.waitForFunction((t) => (document.querySelector('.verdict .pill') || {}).textContent === t, expected, { timeout: 15000 });
    } catch (e) {
      // Diagnostic en CI (captures non consultables) : ce que l'écran montre à la place.
      const seen = await page.evaluate(() => ({
        hash: location.hash,
        pill: (document.querySelector('.verdict .pill') || {}).textContent || null,
        result: ((document.querySelector('.sim-result') || {}).textContent || '').slice(0, 300),
        dialog: ((document.querySelector('dialog[open], .modal, [role="dialog"]') || {}).textContent || '').slice(0, 300),
      }));
      throw new Error('Verdict « ' + expected + ' » attendu ; écran : ' + JSON.stringify(seen));
    }
  };
  await verdict('Signature ajoutée');
  const received = await page.frameLocator('iframe[title="Message reçu"]').locator('body').innerText();
  if (!received.includes('Alice Martin') || !received.includes('Monsieur Durand')) throw new Error('Message reçu incomplet : ' + received.slice(0, 200));
  await page.screenshot({ path: shots + '/console-tester-passerelle.png', fullPage: true });
  await page.check('input[name="sim-scenario"][value="modified"]');
  await verdict('Signature rétablie');
  await page.check('input[name="sim-scenario"][value="handwritten"]');
  await verdict('Signature tapée à la main remplacée');
  const typed = await page.frameLocator('iframe[title="Message reçu"]').locator('body').innerText();
  if (typed.includes('06 99 99 99 99') || !/cordialement/i.test(typed)) throw new Error('Signature tapée à la main non remplacée : ' + typed.slice(0, 300));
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

  // Étape 3 du guide : couleur « Accent » du modèle, visible aussitôt dans Tester la passerelle (sans publier).
  await page.goto(base + '#/templates/classique');
  await openDetail(page);
  await page.click('#tpl-style > summary'); // police et couleurs repliées dans « Nom, police et couleurs » (chantier S1)
  await page.locator('xpath=//label[normalize-space()="Accent"]/following-sibling::input[1]').fill('#aa0000');
  await page.click('button.primary:has-text("Enregistrer")');
  await page.waitForFunction(() => !document.body.dataset.unsaved, null, { timeout: 15000 }); // enregistrement terminé (un ancien message « enregistrée » peut encore être affiché)
  await page.goto(base + '#/simulator');
  await verdict('Signature ajoutée');
  const recolored = await page.frameLocator('iframe[title="Message reçu"]').locator('body').innerHTML();
  if (!/#aa0000/i.test(recolored)) throw new Error('Couleur du modèle non appliquée dans la simulation');

  // Logo choisi sur le PC : envoyé à la console, taille ajustée (400×100 → 200×50), visible dans l'aperçu et la simulation.
  await page.goto(base + '#/templates/classique');
  await openDetail(page);
  await page.click('#tpl-add-block');
  await page.click('button[data-add="image"]');
  const imageCard = page.locator('.block-card').last();
  await imageCard.locator('input[type="file"]').setInputFiles({ name: 'logo.png', mimeType: 'image/png', buffer: png(400, 100) });
  await page.waitForSelector('.block-card img.thumb');
  const size = await page.locator('.block-card').last().locator('input[type="number"]').evaluateAll((inputs) => inputs.map((i) => i.value));
  if (size[0] !== '200' || size[1] !== '50') throw new Error('Taille du logo non ajustée : ' + size.join('×'));
  const imageLoaded = (selector) => page.waitForFunction((sel) => {
    const f = document.querySelector(sel);
    const img = f && f.contentDocument && f.contentDocument.querySelector('img[src*="/api/assets/"]');
    return Boolean(img && img.complete && img.naturalWidth === 400);
  }, selector, { timeout: 8000 });
  await imageLoaded('iframe.preview-frame');
  await page.screenshot({ path: shots + '/console-logo-pc.png', fullPage: true });
  await page.click('button.primary:has-text("Enregistrer")');
  await page.waitForFunction(() => !document.body.dataset.unsaved, null, { timeout: 15000 }); // enregistrement terminé (un ancien message « enregistrée » peut encore être affiché)
  await page.goto(base + '#/simulator');
  await verdict('Signature ajoutée');
  await imageLoaded('iframe[title="Message reçu"]');

  // Étape 4 du guide : règle pour une seule personne (Emma → signature commerciale).
  // (écran « Affectations » : formulaire guidé — signature, population, période, nom.)
  const newAssignment = async ({ name, person, group, from, until }) => {
    await page.goto(base + '#/rules');
    await page.waitForSelector('#assign-list .sig-card');
    await page.click('#rule-new');
    await page.waitForSelector('#step-sig');
    await page.check('input[name="rule-signature"][value="t:commercial"]');
    await page.check(person ? '#target-people' : '#target-groups');
    await page.fill('#target-search', person || group);
    await page.waitForSelector('#target-search-list li');
    await page.keyboard.press('Enter'); // Entrée choisit la première proposition
    await page.waitForSelector('#audience-box ul.uc-chips');
    if (from) {
      await page.check('#rule-period');
      await page.fill('#rule-from', from);
      await page.fill('#rule-until', until);
    }
    await page.fill('#rule-name', name);
    await page.click('#rule-save');
    await page.waitForSelector('#assign-list .sig-card.recent:has-text("' + name + '")');
  };
  await newAssignment({ name: 'Emma — commerciale', person: 'emma.petit' });
  await page.goto(base + '#/simulator');
  await page.selectOption('#sim-sender', 'emma.petit@exemple.fr');
  await page.waitForFunction(() => {
    const f = document.querySelector('iframe[title="Message reçu"]');
    return Boolean(f && f.contentDocument && f.contentDocument.body && f.contentDocument.body.innerText.includes('Découvrez nos offres'));
  }, null, { timeout: 8000 });

  // Signature temporaire : règle « Salon » (groupe Communication → signature commerciale), dans 2 à 4 jours.
  const iso = (days) => { const d = new Date(); d.setDate(d.getDate() + days); return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0'); };
  await newAssignment({ name: 'Salon', group: 'Communication', from: iso(2), until: iso(4) });
  await page.goto(base + '#/result');
  await page.waitForSelector('text=Changements prévus le');
  await page.locator('a.date-link').first().click();
  await page.waitForFunction(() => document.getElementById('result-date') && document.getElementById('result-date').value !== '' && [...document.querySelectorAll('tbody tr')].some((r) => r.innerText.includes('Alice Martin') && r.innerText.includes('Salon')), null, { timeout: 8000 });
  await page.screenshot({ path: shots + '/console-signature-temporaire.png', fullPage: true });
  await page.goto(base + '#/simulator');
  await verdict('Signature ajoutée');
  await page.fill('#sim-date', iso(3));
  await page.dispatchEvent('#sim-date', 'change');
  await page.waitForFunction(() => {
    const f = document.querySelector('iframe[title="Message reçu"]');
    return Boolean(f && f.contentDocument && f.contentDocument.body && f.contentDocument.body.innerText.includes('Découvrez nos offres'));
  }, null, { timeout: 8000 });
  await page.fill('#sim-date', iso(6));
  await page.dispatchEvent('#sim-date', 'change');
  await page.waitForFunction(() => {
    const f = document.querySelector('iframe[title="Message reçu"]');
    return Boolean(f && f.contentDocument && f.contentDocument.body && !f.contentDocument.body.innerText.includes('Découvrez nos offres') && f.contentDocument.body.innerText.includes('Alice Martin'));
  }, null, { timeout: 8000 });

  await page.goto(base + '#/rules');
  await page.waitForSelector('#assign-list .sig-card');
  await page.click('#publish-button');
  await page.click('#review-publish'); // bilan avant l'envoi aux PC
  await page.waitForSelector('#publication-summary >> text=Envoyé aux PC', { timeout: 8000 });
  await page.goto(base + '#/publications');
  await page.click('#publication-1 .row-menu > summary'); // actions rares dans le menu « ⋯ »
  await page.waitForSelector('#publication-1 a:has-text("kit passerelle")');
  const [download] = await Promise.all([page.waitForEvent('download'), page.click('#publication-1 a:has-text("kit passerelle")')]);
  if (download.suggestedFilename() !== 'sigmgr-kit-passerelle-v1.zip') throw new Error('Kit : nom inattendu ' + download.suggestedFilename());
  await page.screenshot({ path: shots + '/console-publications.png', fullPage: true });

  // « Essayer dans votre Outlook » : agent simulé ici (le vrai agent est testé sur Windows en CI et contre la console en .NET).
  const call = (method, path, body) => fetch(new URL(path, base), { method, headers: { 'Content-Type': 'application/json', 'X-SigMgr-Csrf': '1' }, body: body ? JSON.stringify(body) : undefined });
  const agentId = 'a'.repeat(32);
  const account = 'remi.essai@perso.example';
  const checkin = (version) => call('POST', '/api/agent/checkin', { agentId, machine: 'PC-ESSAI', user: 'remi', officeVersion: '16.0', accounts: [account], activeVersion: version });
  await page.goto(base + '#/agents');
  await page.waitForSelector('text=En attente de l\'agent');
  if ((await checkin(0)).status !== 200) throw new Error('Présentation de l\'agent refusée');
  await page.waitForSelector('text=' + account, { timeout: 8000 });
  await page.fill('#trial-name', 'Rémi Essai');
  await page.fill('#trial-title', 'Gérant');
  await page.fill('#trial-phone', '06 11 22 33 44');
  await page.screenshot({ path: shots + '/console-essai-outlook-choix.png', fullPage: true });
  await page.click('#trial-install');
  await page.waitForSelector('text=Installation en cours', { timeout: 8000 });
  const latest = (await (await call('GET', '/api/agents')).json()).latestVersion;
  if (!(latest > 0)) throw new Error('Aucune publication après « Installer dans mon Outlook »');
  await checkin(latest);
  await call('POST', '/api/agent/report', { agentId, appliedVersion: latest, accounts: [{ account, appliedAddress: account, signatureName: 'Signature Manager', status: 'Installed', detail: 'signature installée' }], corrections: 0, message: '' });
  await page.waitForSelector('text=Signature installée dans votre Outlook', { timeout: 10000 });
  await page.check('#strict-mode');
  await page.waitForSelector('text=Mode strict activé');
  if (!(await (await call('GET', '/api/agents')).json()).settings.hideOtherSignatures) throw new Error('Mode strict non enregistré');
  await page.screenshot({ path: shots + '/console-essai-outlook.png', fullPage: true });
  const me = (await (await call('GET', '/api/directory')).json()).find((p) => p.email === account);
  if (!me || me.fields.displayName !== 'Rémi Essai' || me.fields.jobTitle !== 'Gérant') throw new Error('Fiche de l\'utilisateur non créée');
  await page.waitForSelector('text=PC-ESSAI — remi');
  await page.screenshot({ path: shots + '/console-postes.png', fullPage: true });


  // Mode expert (HTML) sur le modèle « Boîte partagée » : HTML prérempli depuis les blocs, contenu dangereux retiré et signalé.
  await page.goto(base + '#/templates/boite-partagee');
  await openDetail(page);
  await page.click('#tpl-advanced > summary'); // le HTML est rangé dans les réglages avancés (chantier UX 2)
  await page.click('button.tab:has-text("Expert (HTML)")');
  await page.waitForFunction(() => (document.getElementById('expert-html') || {}).value && document.getElementById('expert-html').value.includes('{{displayName}}'), null, { timeout: 8000 });
  const expertHtml = await page.inputValue('#expert-html');
  await page.fill('#expert-html', expertHtml + '<p>Mode expert OK</p><script>alert(1)</script><div style="display:flex">x</div>');
  await page.waitForSelector('text=balise <script>');
  await page.waitForSelector('text=Mise en page « flex »');
  await page.locator('.card:has(#expert-html) input[type="file"]').setInputFiles({ name: 'logo.png', mimeType: 'image/png', buffer: png(120, 40) });
  await page.waitForFunction(() => /<img src="asset:[0-9a-f]{32}\.png" alt="Logo" width="120" height="40"/.test(document.getElementById('expert-html').value), null, { timeout: 8000 });
  const previewHtml = await page.frameLocator('iframe.preview-frame').locator('body').innerHTML();
  if (/<script/i.test(previewHtml) || !previewHtml.includes('Mode expert OK')) throw new Error('Aperçu expert incorrect');
  await page.screenshot({ path: shots + '/console-mode-expert.png', fullPage: true });
  await page.click('button.primary:has-text("Enregistrer")');
  await page.waitForFunction(() => !document.body.dataset.unsaved, null, { timeout: 15000 }); // enregistrement terminé (un ancien message « enregistrée » peut encore être affiché)
  await page.goto(base + '#/simulator/contact%40exemple.fr');
  await page.waitForFunction(() => {
    const f = document.querySelector('iframe[title="Message reçu"]');
    return Boolean(f && f.contentDocument && f.contentDocument.body && f.contentDocument.body.innerText.includes('Mode expert OK'));
  }, null, { timeout: 8000 });
  const sent = await page.frameLocator('iframe[title="Message reçu"]').locator('body').innerHTML();
  if (/<script/i.test(sent)) throw new Error('Script présent dans le message reçu');

  await browser.close();
  if (errors.length) throw new Error('Erreurs console : ' + errors.join(' | '));
  console.log('Parcours console : OK');
})().catch((e) => { console.error(e); process.exit(1); });
