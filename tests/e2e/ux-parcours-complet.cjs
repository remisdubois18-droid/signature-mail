// Parcours complet demandé par le commanditaire (chantier UX 2, section 6), données fictives « Ville de Montval ».
// Usage : node tests/e2e/ux-parcours-complet.cjs http://127.0.0.1:5092/ <dossier captures>  (console neuve)
// 1. Une personne de la communication crée une bannière « Portes ouvertes », l'affecte au groupe Conservatoire pour deux
//    semaines, exclut la boîte partagée, vérifie les bénéficiaires (écart 45 → 43 expliqué, trois dates) et publie.
// 2. Un technicien part du suivi de la publication, trouve le poste d'une agente encore sur l'ancienne version et
//    détermine, depuis les fiches, si l'écart vient de l'affectation prévue, de la version publiée ou du dernier retour.
const { chromium } = require('playwright');
const data = require('./donnees/ux-donnees.cjs');

const fail = (message) => { throw new Error(message); };
const iso = (d) => d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  const call = async (method, path, body) => {
    const r = await fetch(new URL(path, base), { method, headers: { 'Content-Type': 'application/json', 'X-SigMgr-Csrf': '1' }, body: body === undefined ? undefined : JSON.stringify(body) });
    return { status: r.status, data: await r.json().catch(() => null) };
  };

  // ---------- situation de départ (préparée par l'administrateur) ----------
  await data.importDirectory(base, 80);
  const rules = (await call('GET', '/api/rules')).data.rules;
  rules.unshift({ name: 'Direction', priority: 0, enabled: true, target: { kind: 'Group', value: 'Direction' }, action: 'ApplyTemplate', templateId: 'classique', lock: 'Enforced' });
  rules.forEach((r, i) => { r.priority = i + 1; });
  if ((await call('PUT', '/api/rules', rules)).status !== 200) fail('Affectation « Direction » non enregistrée');
  if ((await call('POST', '/api/publish')).status !== 200) fail('Publication de départ');
  const teacher = 'camille.martin@' + data.DOMAIN;
  await data.simulateAgent(base, { id: 'f'.repeat(32), machine: 'PC-CONSERV-07', user: 'cmartin', accounts: [teacher], appliedVersion: 1 });
  await data.simulateAgent(base, { id: 'a'.repeat(32), machine: 'PC-CONSERV-01', user: 'crousseau', accounts: ['camille.rousseau@' + data.DOMAIN], appliedVersion: 1 });

  const browser = await chromium.launch();
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'fr-FR' });
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', (e) => errors.push(e.message));
  page.on('console', (m) => { if (m.type() === 'error' && !/status of 409/.test(m.text())) errors.push(m.text()); });

  // ---------- 1. communication : bannière « Portes ouvertes » ----------
  await page.goto(base + '#/templates');
  await page.click('#tpl-create');
  await page.waitForSelector('.tpl-create-dialog .tpl-starter[data-starter="banniere"]');
  await page.check('.tpl-starter-radio[value="banniere"]');
  await page.fill('#tpl-create-name', 'Portes ouvertes');
  await page.keyboard.press('Enter');
  // La mise en page détaillée (chaque élément) est repliée : on l'ouvre pour régler la bannière.
  await page.waitForSelector('#tpl-structure-fold > summary');
  if ((await page.getAttribute('#tpl-structure-fold', 'open')) === null) await page.click('#tpl-structure-fold > summary');
  await page.waitForSelector('.block-card[data-type="banner"]');
  const banner = page.locator('.block-card[data-type="banner"]');
  await banner.locator('.block-toggle').click();
  await banner.locator('input[placeholder^="Ex. : Portes ouvertes"]').fill('Portes ouvertes du Conservatoire');
  await banner.locator('input[placeholder="https://www.votre-site.fr/evenement"]').fill('https://www.' + data.DOMAIN + '/portes-ouvertes');
  // Aperçu pour une professeure du Conservatoire.
  await page.fill('#tpl-preview-search', 'Camille Martin');
  await page.waitForTimeout(600);
  await page.screenshot({ path: shots + '/parcours-1-editeur-banniere.png', fullPage: false });
  await page.keyboard.press('Control+s');
  await page.waitForFunction(() => /^#\/templates\/t-/.test(location.hash), null, { timeout: 10000 });
  const templateId = (await page.evaluate(() => location.hash)).split('/')[2];
  await page.waitForSelector('#tpl-next #tpl-assign');
  await page.click('#tpl-next #tpl-assign');

  // ---------- affectation au groupe Conservatoire pour deux semaines, boîte partagée exclue ----------
  await page.waitForSelector('h1:has-text("Donner une signature à des personnes")');
  const start = new Date(); start.setDate(start.getDate() + 7);
  const end = new Date(start); end.setDate(end.getDate() + 13);
  await page.click('#target-groups');
  await page.fill('#target-search', 'conserv');
  await page.waitForSelector('#target-search-list:not([hidden]) >> text=Conservatoire');
  await page.keyboard.press('Enter');
  await page.waitForSelector('#audience-box ul.uc-chips >> text=Groupe Conservatoire');
  await page.click('#rule-period');
  await page.fill('#rule-from', iso(start));
  await page.fill('#rule-until', iso(end));
  await page.waitForSelector('#rule-sentence >> text=reçoit la signature « Portes ouvertes »');
  await page.click('#target-exceptions > summary');
  await page.fill('#target-except', 'accueil');
  await page.waitForSelector('#target-except-list li');
  await page.keyboard.press('Enter');
  await page.waitForSelector('#audience-box ul.uc-chips[aria-label="Exceptions"] >> text=Conservatoire — Accueil');
  await page.waitForSelector('#check-population >> text=45 personnes');
  await page.waitForFunction(() => document.querySelector('#check-applied strong') && document.querySelector('#check-applied strong').textContent === '43', null, { timeout: 10000 });
  // Camille Rousseau (aussi dans « Direction ») reçoit la campagne pendant ses dates : la plus précise dans le temps l'emporte.
  const gap = await page.innerText('#check-gap');
  if (gap.includes('Camille Rousseau')) fail('Camille Rousseau reçoit la campagne pendant ses dates : pas dans l\'écart');
  for (const expected of ['2 personnes ne la recevront pas', 'Conservatoire — Accueil', 'Bastien Lemoine']) {
    if (!gap.includes(expected)) fail('Écart 45 → 43 mal expliqué, attendu « ' + expected + ' » : ' + gap);
  }
  await page.click('#check-dates');
  await page.waitForSelector('#timeline-verdict >> text=chacun retrouve sa signature d\'avant');
  await page.screenshot({ path: shots + '/parcours-2-affectation.png', fullPage: true });
  await page.click('#rule-save');
  await page.waitForSelector('#assign-list .sig-card:has-text("Le groupe Conservatoire, sauf Conservatoire — Accueil, reçoit la signature « Portes ouvertes »")');
  const row = page.locator('#assign-list .sig-card:has-text("Portes ouvertes")');
  await row.locator('.assign-who:has-text("43 personnes")').waitFor({ timeout: 15000 });
  await page.screenshot({ path: shots + '/parcours-3-affectations.png', fullPage: true });

  // Vérifier les bénéficiaires (Qui reçoit quoi, au premier jour), puis revenir.
  await row.locator('.assign-who a, a.assign-who, .assign-who').first().click();
  await page.waitForSelector('#result-count');
  await page.waitForSelector('#back-link .back-chip');
  await page.screenshot({ path: shots + '/parcours-4-beneficiaires.png', fullPage: false });
  await page.click('#back-link .back-chip');
  await page.waitForSelector('#assign-list .sig-card');

  // ---------- publier : revue d'impact, puis suivi ----------
  await page.click('#publish-button');
  await page.waitForSelector('.review-dialog >> text=Portes ouvertes');
  await page.waitForSelector('#review-changed');
  const review = await page.innerText('.review-dialog');
  if (!review.includes('changent de signature')) fail('Revue : changements attendus');
  await page.waitForTimeout(300);
  await page.screenshot({ path: shots + '/parcours-5-revue.png' });
  await page.click('#review-publish');
  await page.waitForSelector('#publication-summary >> text=Envoyé aux PC', { timeout: 10000 });
  await page.waitForSelector('#publication-fleet >> text=0 PC sur 2 a confirmé cet envoi');

  // Le poste de Camille Rousseau applique la version 2 ; celui de Camille Martin reste en version 1.
  await data.simulateAgent(base, { id: 'a'.repeat(32), machine: 'PC-CONSERV-01', user: 'crousseau', accounts: ['camille.rousseau@' + data.DOMAIN], appliedVersion: 2 });
  await page.reload();
  await page.waitForSelector('#publication-fleet >> text=1 PC sur 2 a confirmé cet envoi');
  await page.waitForSelector('#publication-fleet >> text=PC-CONSERV-07');
  await page.screenshot({ path: shots + '/parcours-6-suivi.png', fullPage: true });

  // ---------- 2. technicien : d'où vient l'écart ? ----------
  await page.click('#publication-fleet a:has-text("PC-CONSERV-07")');
  await page.waitForSelector('#agent-diagnostic .diag-conclusion', { timeout: 15000 });
  const diagnostic = await page.innerText('#agent-diagnostic');
  if (!diagnostic.includes('L\'écart vient du PC') || !diagnostic.includes('l\'envoi n° 1')) fail('Diagnostic du PC : ' + diagnostic);
  await page.screenshot({ path: shots + '/parcours-7-poste.png', fullPage: true });
  await page.click('#agent-diagnostic a:has-text("Camille Martin")');
  await page.waitForSelector('#dir-diag');
  await page.waitForSelector('#dir-postes .dir-postes-table');
  const fiche = await page.innerText('#view');
  for (const expected of ['Dernier envoi (n° 2)', 'Envoi n° 2 confirmé par 0 PC sur 1', 'PC-CONSERV-07']) {
    if (!fiche.includes(expected)) fail('Fiche de Camille Martin, attendu « ' + expected + ' »');
  }
  await page.screenshot({ path: shots + '/parcours-8-fiche-personne.png', fullPage: true });
  // Retour au poste, puis au suivi de la publication.
  await page.click('#back-link .back-chip');
  await page.waitForSelector('#agent-diagnostic');
  await page.click('#back-link .back-chip');
  await page.waitForSelector('#publication-fleet');

  // ---------- tableau de bord ----------
  await page.goto(base + '#/home');
  await page.waitForSelector('#home-confirmed >> text=Confirmé par 1 PC sur 2');
  await page.screenshot({ path: shots + '/parcours-9-tableau-de-bord.png', fullPage: true });

  if (errors.length) fail('Erreurs dans la page : ' + errors.join(' | '));
  if (templateId === undefined) fail('Modèle non créé');
  await browser.close();
  console.log('Parcours complet : OK');
})().catch((e) => { console.error(e); process.exit(1); });
