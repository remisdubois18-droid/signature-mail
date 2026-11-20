// Refonte « agir d'abord », parcours 3 : retrouver la signature d'une personne depuis l'accueil et comprendre pourquoi
// son PC signale encore l'ancienne version ; corriger son numéro va droit au champ.
// Usage : node tests/e2e/refonte-personne.cjs http://127.0.0.1:5092/ <dossier captures>  (console neuve, mode poste)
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
  const person = data.people(80)[3];
  assert((await call('POST', 'api/publish', {})).status === 200, 'Premier envoi impossible');
  // Son PC confirme l'envoi n° 1.
  await data.simulateAgent(base, { id: 'a'.repeat(32), machine: 'PC-ACCUEIL-02', user: 'agent', accounts: [person.email], appliedVersion: 1 });
  // Une bannière permanente est ajoutée et envoyée (envoi n° 2) ; le PC ne s'est pas encore manifesté depuis.
  const saved = await call('POST', 'api/ajouts', { rule: { name: 'Label', target: { kind: 'All' } }, template: { name: 'Label', blocks: [{ type: 'text', text: 'Ville labellisée' }] } });
  assert(saved.status === 200, 'Bannière non enregistrée');
  const second = await call('POST', 'api/publish', {});
  assert(second.status === 200 && second.data.version === 2, 'Deuxième envoi impossible');

  const browser = await chromium.launch();
  const errors = [];
  try {
    const page = await (await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'fr-FR' })).newPage();
    page.on('pageerror', (e) => errors.push(e.message));
    page.on('console', (m) => { if (m.type() === 'error' && !/Failed to load resource/.test(m.text())) errors.push(m.text()); });

    // Depuis l'accueil : on tape le nom, la fiche s'ouvre.
    await page.goto(base + '#/home');
    await page.waitForSelector('#home-person');
    await page.fill('#home-person', person.name.split(' ')[1]);
    await page.waitForSelector('#home-person-list li[role="option"]');
    await page.keyboard.press('Enter');
    await page.waitForFunction(() => location.hash.startsWith('#/directory?personne='));
    await page.waitForSelector('#dir-explain');
    await page.waitForSelector('#dir-pc .dir-pc-item');
    const fiche = await page.locator('#view').textContent();
    assert(fiche.includes(person.name), 'Mauvaise fiche ouverte');
    // La signature prévue (avec la bannière), la raison, les coordonnées utilisées, le dernier retour de son PC.
    assert((await page.locator('#dir-explain').innerText()).includes('reçoit la signature'), 'Raison absente');
    assert((await page.locator('#dir-banners').innerText()).includes('Label'), 'Bannière absente de la fiche');
    assert(await page.locator('#dir-coordonnees .dir-coord').count() > 0, 'Coordonnées utilisées absentes');
    const pc = await page.locator('#dir-pc').innerText();
    assert(pc.includes('PC-ACCUEIL-02'), 'PC de la personne absent');
    assert(/n° 1/.test(pc) && /n° 2|dernier envoi/i.test(pc), 'Écart entre envois non expliqué : ' + pc);
    assert(pc.includes('Ce qu\'il faut faire'), 'Action à mener absente : ' + pc);
    assert(!/\bposte\b|publication|affectation|modèle/i.test(fiche), 'Mot technique dans la fiche');
    await page.screenshot({ path: shots + '/refonte-3-fiche.png', fullPage: true });

    // Corriger son numéro : le formulaire s'ouvre sur le champ.
    const fix = page.locator('#dir-coordonnees .dir-coord[data-field="telephone"] a.dir-fix');
    assert(await fix.count() === 1, 'Lien « Corriger » du téléphone absent');
    await fix.click();
    await page.waitForFunction(() => location.hash.includes('champ=telephone'));
    await page.waitForFunction(() => document.activeElement && /telephone/i.test(document.activeElement.id || document.activeElement.name || ''));
    await page.screenshot({ path: shots + '/refonte-3-champ.png' });
  } finally {
    await browser.close();
  }
  assert(!errors.length, 'Erreurs JavaScript : ' + errors.join(' | '));
  console.log('Parcours refonte (signature d\'une personne, PC en retard expliqué, correction ciblée) : OK');
})().catch((e) => { console.error(e); process.exit(1); });
