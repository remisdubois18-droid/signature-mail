// « Mes coordonnées » : la fenêtre que le PC ouvre pour la personne. Elle corrige son téléphone, masque son portable,
// choisit une adresse connue, voit sa signature changer, enregistre ; une personne hors de l'annuaire crée sa fiche ;
// sans PC identifié, la fenêtre renvoie au menu Démarrer. Ici le PC est simulé (en-tête X-SigMgr-Agent du relais).
// Usage : node tests/e2e/mes-coordonnees.cjs http://127.0.0.1:5092/ <dossier captures>  (console neuve, mode poste)
const { chromium } = require('playwright');
const data = require('./donnees/ux-donnees.cjs');

const assert = (ok, message) => { if (!ok) throw new Error(message); };

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  const call = async (method, p, body) => {
    const r = await fetch(new URL(p, base), { method, headers: { 'Content-Type': 'application/json', 'X-SigMgr-Csrf': '1' }, body: body === undefined ? undefined : JSON.stringify(body) });
    return { status: r.status, data: await r.json().catch(() => null) };
  };
  await data.importDirectory(base, 80);
  assert((await call('POST', 'api/publish', {})).status === 200, 'Premier envoi impossible');
  const person = data.people(80)[4];
  const pcId = 'd'.repeat(32);
  await data.simulateAgent(base, { id: pcId, machine: 'PC-ACCUEIL-07', user: 'agent', accounts: [person.email], appliedVersion: 1 });
  const newcomer = 'stagiaire.ete@' + data.DOMAIN;
  const pc2 = 'e'.repeat(32);
  await data.simulateAgent(base, { id: pc2, machine: 'PC-STAGE-01', user: 'stagiaire', accounts: [newcomer], appliedVersion: 1 });

  const browser = await chromium.launch();
  const errors = [];
  try {
    // ---------- La personne corrige ses coordonnées ----------
    const context = await browser.newContext({ viewport: { width: 780, height: 900 }, locale: 'fr-FR', extraHTTPHeaders: { 'X-SigMgr-Agent': pcId } });
    const page = await context.newPage();
    page.on('pageerror', (e) => errors.push(e.message));
    page.on('console', (m) => { if (m.type() === 'error' && !/Failed to load resource/.test(m.text())) errors.push(m.text()); });
    await page.goto(base + 'moi/');
    await page.waitForSelector('#moi-telephone');
    const text = await page.locator('#moi').innerText();
    assert(!/modèle|affectation|publication|\bposte\b/i.test(text), 'Mot technique dans la fenêtre : ' + text);
    assert(await page.inputValue('#moi-surname') !== '', 'Nom non pré-rempli');
    await page.waitForSelector('#moi-preview-body iframe');
    await page.screenshot({ path: shots + '/mes-coordonnees-1-ouverture.png', fullPage: true });

    await page.fill('#moi-telephone', '0470998877');
    await page.fill('#moi-internalPhone', '4521');
    await page.fill('#moi-mobile', '0611223344');
    await page.uncheck('#moi-mobile-show');
    if (await page.locator('#moi-address-pick').count()) await page.selectOption('#moi-address-pick', '0');
    assert((await page.inputValue('#moi-street')).length > 0, 'Adresse connue non reprise');
    // L'aperçu suit la saisie (numéro mis en forme), avant tout enregistrement.
    await page.waitForFunction(() => {
      const f = document.querySelector('#moi-preview-body iframe');
      return f && f.contentDocument && f.contentDocument.body && f.contentDocument.body.textContent.includes('04 70 99 88 77');
    }, null, { timeout: 10000 });
    await page.click('#moi-save');
    await page.waitForSelector('#moi-saved');
    assert((await page.locator('#moi-saved').innerText()).includes('prochain envoi'), 'Message après enregistrement');
    await page.screenshot({ path: shots + '/mes-coordonnees-2-enregistre.png', fullPage: true });

    const saved = (await call('GET', 'api/directory')).data.find((p) => p.email === person.email);
    assert(saved.fields.telephone === '04 70 99 88 77' && saved.fields.internalPhone === '4521', 'Coordonnées non enregistrées : ' + JSON.stringify(saved.fields));
    assert((saved.hiddenFields || []).includes('mobile'), 'Portable non masqué');
    assert(saved.localFields && saved.localFields.telephone && saved.localFields.telephone.by === 'personne', 'Correction de la personne non notée');
    const status = (await call('GET', 'api/status')).data;
    assert(status.pendingCount > 0, 'La modification doit attendre « Envoyer aux PC »');
    // Après enregistrement : la provenance est dite.
    assert((await page.locator('[data-field="telephone"] .moi-note').innerText()).includes('Corrigé par vous'), 'Provenance non indiquée');

    // Numéro invalide : refusé à côté du champ.
    await page.fill('#moi-mobile', 'appelez-moi');
    await page.click('#moi-save');
    await page.waitForSelector('#moi-mobile-error:not([hidden])');
    assert(await page.getAttribute('#moi-mobile', 'aria-invalid') === 'true', 'Champ invalide non signalé');
    await context.close();

    // ---------- Dans la console : la fiche dit qui a corrigé, et le portable masqué ----------
    const admin = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'fr-FR' });
    const console1 = await admin.newPage();
    console1.on('pageerror', (e) => errors.push(e.message));
    await console1.goto(base + '#/directory?personne=' + encodeURIComponent(saved.id));
    await console1.waitForSelector('#dir-coordonnees .dir-coord[data-field="telephone"]');
    const phoneRow = await console1.locator('#dir-coordonnees .dir-coord[data-field="telephone"]').innerText();
    assert(phoneRow.includes('corrigé par la personne depuis son PC'), 'Provenance absente de la fiche : ' + phoneRow);
    await console1.screenshot({ path: shots + '/mes-coordonnees-4-fiche-console.png', fullPage: true });
    await admin.close();

    // ---------- Une personne hors de l'annuaire crée sa fiche ----------
    const ctx2 = await browser.newContext({ viewport: { width: 780, height: 900 }, locale: 'fr-FR', extraHTTPHeaders: { 'X-SigMgr-Agent': pc2 } });
    const page2 = await ctx2.newPage();
    page2.on('pageerror', (e) => errors.push(e.message));
    await page2.goto(base + 'moi/');
    await page2.waitForSelector('#moi-givenName');
    assert((await page2.locator('.moi-intro').innerText()).includes('pas encore dans l\'annuaire'), 'Personne hors annuaire non accueillie');
    await page2.fill('#moi-givenName', 'Léa');
    await page2.fill('#moi-surname', 'Stagiaire');
    await page2.fill('#moi-jobTitle', 'Stagiaire communication');
    await page2.fill('#moi-telephone', '04 70 00 00 42');
    await page2.click('#moi-save');
    await page2.waitForSelector('#moi-saved');
    const created = (await call('GET', 'api/directory')).data.find((p) => p.email === newcomer);
    assert(created && created.fields.displayName === 'Léa Stagiaire', 'Fiche non créée : ' + JSON.stringify(created));
    await page2.screenshot({ path: shots + '/mes-coordonnees-3-nouvelle-personne.png', fullPage: true });
    await ctx2.close();

    // ---------- Fenêtre ouverte d'elle-même (invitation) : elle dit pourquoi ----------
    const ctx4 = await browser.newContext({ viewport: { width: 780, height: 700 }, locale: 'fr-FR', extraHTTPHeaders: { 'X-SigMgr-Agent': pc2 } });
    const page4 = await ctx4.newPage();
    await page4.goto(base + 'moi/?invitation=1');
    await page4.waitForSelector('#moi-invite');
    assert((await page4.locator('#moi-invite').innerText()).includes('menu Démarrer'), 'Invitation non expliquée');
    await ctx4.close();

    // ---------- Sans PC identifié : renvoi au menu Démarrer ----------
    const ctx3 = await browser.newContext({ viewport: { width: 780, height: 600 }, locale: 'fr-FR' });
    const page3 = await ctx3.newPage();
    await page3.goto(base + 'moi/');
    await page3.waitForSelector('.moi-problem');
    assert((await page3.locator('.moi-problem').innerText()).includes('menu Démarrer'), 'Message sans PC');
    await ctx3.close();
  } finally {
    await browser.close();
  }
  assert(!errors.length, 'Erreurs JavaScript : ' + errors.join(' | '));
  console.log('Parcours « Mes coordonnées » (correction, portable masqué, adresse connue, aperçu, nouvelle personne) : OK');
})().catch((e) => { console.error(e); process.exit(1); });
