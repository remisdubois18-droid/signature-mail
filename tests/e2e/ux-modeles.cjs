// Parcours « Modèles de signature » (chantier UX 2, section 3) dans Chromium (Playwright requis).
// Usage : node tests/e2e/ux-modeles.cjs http://127.0.0.1:5092/ <dossier captures>  (console neuve, données de démonstration)
// Une personne de la communication crée une bannière « Portes ouvertes » à partir du point de départ « Avec bannière »,
// vérifie l'aperçu (profil sans mobile), annule / rétablit, corrige une erreur depuis « Vérifications », enregistre, puis
// passe à « Affecter cette signature ». Catalogue, menu au clavier, tablette, annuaire volumineux.
const { chromium } = require('playwright');
const zlib = require('zlib');

function png(width, height, rgb = [11, 83, 148]) {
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
  const browser = await chromium.launch();
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 } });
  const page = await context.newPage();
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error' && !/status of 409|status of 400/.test(m.text())) errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(e.message));
  const call = async (method, path, body, raw) => {
    const r = await fetch(new URL(path, base), { method, headers: raw ? { 'X-SigMgr-Csrf': '1' } : { 'Content-Type': 'application/json', 'X-SigMgr-Csrf': '1' }, body: raw || (body ? JSON.stringify(body) : undefined) });
    return { status: r.status, data: await r.json().catch(() => null) };
  };
  const templateCount = async () => (await call('GET', '/api/templates')).data.length;
  const previewText = () => page.evaluate(() => {
    const f = document.querySelector('#tpl-preview-box iframe.preview-frame');
    return f && f.contentDocument && f.contentDocument.body ? f.contentDocument.body.innerText : '';
  });
  const waitPreview = (predicate) => page.waitForFunction((src) => {
    const f = document.querySelector('#tpl-preview-box iframe.preview-frame');
    const text = f && f.contentDocument && f.contentDocument.body ? f.contentDocument.body.innerText : '';
    return src.every(([kind, value]) => (kind === '+' ? text.includes(value) : !text.includes(value)));
  }, predicate, { timeout: 8000 });
  const noOverflow = async (where) => {
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    if (overflow > 2) fail('Débordement horizontal (' + where + ') : ' + overflow + ' px');
  };

  // ---------- catalogue : miniature, état, utilisation réelle cliquable avec retour ----------
  await page.goto(base + '#/templates');
  const classic = page.locator('.tpl-card[data-template="classique"]');
  await classic.waitFor();
  // Carte simplifiée (chantier S1) : nom, état seulement s'il y a quelque chose à publier, « Reçu par N personnes » ;
  // l'affectation est dans l'infobulle du nombre et dans le menu « ⋯ ».
  const card = await classic.innerText();
  if (!card.includes('Jamais publié') || !card.includes('Reçu par 3 personnes')) fail('Carte du modèle classique : ' + card);
  if ((await classic.locator('a.tpl-count-link').getAttribute('title')) !== 'Affectation « Tous les utilisateurs »') fail('Infobulle du nombre de personnes');
  if ((await page.locator('.tpl-card button.primary').count()) !== 0) fail('Un seul bouton bleu attendu à l\'écran (« Créer un modèle »)');
  await page.waitForFunction(() => {
    const f = document.querySelector('.tpl-card[data-template="classique"] iframe');
    return Boolean(f && f.contentDocument && f.contentDocument.body && f.contentDocument.body.innerText.includes('Alice Martin'));
  }, null, { timeout: 8000 });
  await page.screenshot({ path: shots + '/ux-modeles-catalogue.png', fullPage: true });
  await classic.locator('a.tpl-count-link').click();
  await page.waitForFunction(() => location.hash === '#/result/template:classique');
  await page.waitForSelector('#back-link .back-chip:has-text("Retour : Modèles de signature")');
  await page.click('#back-link .back-chip');
  await page.waitForFunction(() => location.hash === '#/templates');
  await page.waitForSelector('.tpl-card[data-template="classique"]');

  // Menu « ⋯ » au clavier : flèche bas ouvre et sélectionne, Échap referme et rend le focus. L'affectation qui utilise
  // le modèle y est citée (elle ouvre le formulaire de l'affectation, avec retour).
  const more = classic.locator('.tpl-menu-button');
  await more.focus();
  await page.keyboard.press('ArrowDown');
  await page.waitForFunction(() => document.activeElement && document.activeElement.getAttribute('role') === 'menuitem' && document.activeElement.textContent === 'Affecter cette signature');
  await page.keyboard.press('ArrowDown');
  if ((await page.evaluate(() => document.activeElement.textContent)) !== 'Voir l\'affectation « Tous les utilisateurs »') fail('Affectation absente du menu');
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('ArrowDown');
  if ((await page.evaluate(() => document.activeElement.textContent)) !== 'Dupliquer') fail('Navigation au clavier dans le menu');
  await page.keyboard.press('End');
  if ((await page.evaluate(() => document.activeElement.textContent)) !== 'Supprimer…') fail('Touche Fin dans le menu');
  await page.keyboard.press('Escape');
  if (!(await more.evaluate((b) => b === document.activeElement && b.getAttribute('aria-expanded') === 'false'))) fail('Échap ne referme pas le menu');
  await more.click();
  await classic.locator('[role="menuitem"]:has-text("Voir l\'affectation")').click();
  await page.waitForFunction(() => location.hash.startsWith('#/rules?regle='));
  await page.waitForSelector('#back-link .back-chip:has-text("Retour")');
  await page.click('#back-link .back-chip');
  await page.waitForFunction(() => location.hash === '#/templates');
  await classic.waitFor();
  // Supprimer un modèle utilisé : refus expliqué, avec lien vers l'affectation.
  await classic.locator('.tpl-menu-button').click();
  await classic.locator('[role="menuitem"]:has-text("Supprimer")').click();
  await page.waitForSelector('dialog:has-text("Suppression impossible") a:has-text("Ouvrir l\'affectation « Tous les utilisateurs »")');
  await page.keyboard.press('Escape');

  // ---------- création : fermer avant de confirmer ne crée rien ----------
  await page.click('#tpl-create');
  await page.waitForSelector('.tpl-create-dialog .tpl-starter[data-starter="banniere"]');
  if ((await page.locator('.tpl-starter').count()) !== 5) fail('Cinq points de départ attendus');
  await page.waitForFunction(() => [...document.querySelectorAll('.tpl-starter iframe')].every((f) => f.contentDocument && f.contentDocument.body && (f.contentDocument.body.innerText.trim().length > 0 || f.contentDocument.body.querySelector('img'))));
  await page.screenshot({ path: shots + '/ux-modeles-creation.png' });
  await page.keyboard.press('Escape');
  await page.waitForSelector('.tpl-create-dialog', { state: 'detached' });
  if ((await templateCount()) !== 3) fail('Un modèle a été créé en fermant la fenêtre');
  // Nom obligatoire, puis point de départ « Avec bannière » choisi au clavier.
  await page.click('#tpl-create');
  await page.waitForSelector('.tpl-create-dialog');
  await page.focus('.tpl-starter-radio[value="institutionnelle"]');
  await page.keyboard.press('ArrowRight');
  await page.keyboard.press('ArrowRight');
  if (!(await page.isChecked('.tpl-starter-radio[value="banniere"]'))) fail('Choix du point de départ au clavier');
  await page.click('#tpl-create-continue');
  await page.waitForSelector('.tpl-create-dialog .field-error:has-text("Donnez un nom au modèle.")');
  await page.fill('#tpl-create-name', 'Portes ouvertes');
  await page.keyboard.press('Enter');
  await page.waitForFunction(() => location.hash.startsWith('#/templates/nouveau?') && location.hash.includes('depart=banniere'));
  await page.waitForSelector('.block-card[data-type="banner"]');
  await page.waitForSelector('.tpl-state:has-text("Pas encore enregistré")');
  if ((await templateCount()) !== 3) fail('Le brouillon a été créé avant « Enregistrer »');
  // Quitter le brouillon sans enregistrer : rien n'est créé.
  await page.click('.nav-item[data-view="directory"]');
  await page.waitForSelector('dialog:has-text("n\'est pas encore enregistré")');
  await page.click('dialog button[data-choice="leave"]');
  await page.waitForFunction(() => location.hash === '#/directory');
  if ((await templateCount()) !== 3) fail('Le brouillon abandonné a été créé');

  // ---------- éditeur : bannière « Portes ouvertes » ----------
  await page.goto(base + '#/templates/nouveau?depart=banniere&nom=Portes%20ouvertes');
  await page.waitForSelector('.block-card[data-type="banner"]');
  // Un seul bloc ouvert à la fois.
  const banner = page.locator('.block-card[data-type="banner"]');
  await banner.locator('.block-toggle').click();
  if ((await page.locator('.block-card.selected').count()) !== 1 || (await page.locator('.block-body').count()) !== 1) fail('Plusieurs blocs ouverts');
  await banner.locator('input[type="file"]').setInputFiles({ name: 'portes-ouvertes.png', mimeType: 'image/png', buffer: png(1200, 240, [128, 30, 90]) });
  await banner.locator('img.thumb').waitFor();
  await banner.locator('input[placeholder^="Ex. : Portes ouvertes"]').fill('Portes ouvertes du Conservatoire — 1er au 15 mars');
  await banner.locator('input[placeholder="https://www.votre-site.fr/evenement"]').fill('https://www.exemple.fr/portes-ouvertes');
  await waitPreview([['+', 'Alice Martin']]);
  await page.waitForFunction(() => {
    const f = document.querySelector('#tpl-preview-box iframe');
    return f && f.contentDocument && /alt="Portes ouvertes du Conservatoire/.test(f.contentDocument.body.innerHTML);
  }, null, { timeout: 8000 });

  // Aperçu pour un profil d'essai sans téléphone (champ unique « Aperçu pour… ») : lignes masquées, expliquées dans le
  // réglage du bloc.
  await page.click('#tpl-preview-search');
  await page.click('#tpl-preview-list [data-value="essai:sans-telephone"]');
  if ((await page.inputValue('#tpl-preview-search')) !== 'Profil d\'essai : Téléphone absent') fail('Profil d\'essai non affiché dans « Aperçu pour… »');
  await waitPreview([['+', 'Jean Martin'], ['-', 'Mobile :'], ['-', 'Tél. :']]);
  const mobile = page.locator('.block-card[data-type="field"]', { hasText: 'Mobile' });
  await page.waitForFunction(() => [...document.querySelectorAll('.block-card[data-type="field"]')].some((c) => c.classList.contains('is-hidden') && c.textContent.includes('Mobile')));
  await mobile.locator('.block-toggle').click();
  const reason = await mobile.locator('.tpl-hidden-reason').innerText();
  if (!reason.startsWith('Ligne masquée car le mobile est vide')) fail('Explication de la ligne masquée : ' + reason);
  await page.waitForSelector('#tpl-hidden-summary:has-text("2 lignes masquées")');
  await page.screenshot({ path: shots + '/ux-modeles-editeur-masque.png' });

  // ---------- annuler / rétablir : texte, déplacement, suppression ----------
  const identity = page.locator('.block-list[data-depth="0"] > .block-card').first();
  await identity.locator('.block-toggle').click();
  const identityText = identity.locator('textarea');
  await identityText.fill('{{displayName}} — Conservatoire');
  await waitPreview([['+', 'Jean Martin — Conservatoire']]);
  await page.keyboard.press('Control+z');
  await page.waitForFunction(() => document.querySelector('.block-list[data-depth="0"] > .block-card textarea').value === '{{displayName}}');
  await page.keyboard.press('Control+y');
  await page.waitForFunction(() => document.querySelector('.block-list[data-depth="0"] > .block-card textarea').value === '{{displayName}} — Conservatoire');
  const order = () => page.$$eval('.block-list[data-depth="0"] > .block-card', (cards) => cards.map((c) => c.querySelector('.block-type').textContent));
  const before = await order();
  await page.locator('.block-list[data-depth="0"] > .block-card').first().locator('.block-handle').focus();
  await page.keyboard.press('ArrowDown');
  const moved = await order();
  if (moved[1] !== before[0]) fail('Déplacement au clavier : ' + moved.join(', '));
  await page.click('#tpl-undo');
  if ((await order()).join('|') !== before.join('|')) fail('Annuler le déplacement');
  const count = (await order()).length;
  // Les actions d'un bloc apparaissent sur le bloc ouvert (chantier S1).
  const spacer = page.locator('.block-card[data-type="spacer"]').first();
  if ((await spacer.locator('button[aria-label^="Supprimer"]').count()) !== 0) fail('Actions visibles sur un bloc fermé');
  await spacer.locator('.block-toggle').click();
  await spacer.locator('button[aria-label^="Supprimer"]').click();
  if ((await order()).length !== count - 1) fail('Suppression du bloc');
  await page.click('button:has-text("Annuler la suppression")');
  if ((await order()).length !== count) fail('Annuler la suppression');
  await page.click('#tpl-redo');
  if ((await order()).length !== count - 1) fail('Rétablir la suppression');
  await page.click('#tpl-undo');

  // ---------- erreur bloquante : cliquer l'erreur ouvre le bloc concerné ----------
  await banner.locator('.block-toggle').click();
  await banner.locator('input[placeholder="https://www.votre-site.fr/evenement"]').fill('pas une adresse');
  await identity.locator('.block-toggle').click();
  const issue = page.locator('#tpl-issues .tpl-issue-link', { hasText: 'Bannière' }).first();
  await issue.waitFor({ timeout: 8000 });
  // L'encadré « Vérifications » n'apparaît qu'en cas de problème.
  await page.waitForSelector('#tpl-issues .tpl-checks-title:has-text("Vérifications — 1 erreur à corriger")');
  await issue.click();
  await page.waitForSelector('.block-card[data-type="banner"].selected');
  if (!(await page.evaluate(() => document.activeElement && document.activeElement.closest('.block-card[data-type="banner"]') !== null))) fail('Le focus n\'est pas dans le bloc de l\'erreur');
  await banner.locator('input[placeholder="https://www.votre-site.fr/evenement"]').fill('https://www.exemple.fr/portes-ouvertes');
  await page.waitForSelector('#tpl-issues .tpl-ok');
  if (await page.isVisible('#tpl-issues .tpl-checks-title')) fail('Encadré « Vérifications » affiché sans problème');

  // ---------- enregistrement (Ctrl+S) : le modèle est créé, puis « Affecter cette signature » ----------
  await page.keyboard.press('Control+s');
  await page.waitForFunction(() => /^#\/templates\/t-/.test(location.hash));
  await page.waitForSelector('#tpl-next:has-text("Modèle « Portes ouvertes » créé.")');
  if ((await templateCount()) !== 4) fail('Modèle non créé à l\'enregistrement');
  const id = decodeURIComponent((await page.evaluate(() => location.hash)).split('/')[2]);
  const saved = (await call('GET', '/api/templates/' + encodeURIComponent(id))).data;
  if (saved.name !== 'Portes ouvertes' || saved.blocks[0].text !== '{{displayName}} — Conservatoire') fail('Contenu enregistré : ' + JSON.stringify(saved.blocks[0]));
  if (!saved.blocks.some((b) => b.type === 'banner' && /^asset:/.test(b.source) && b.linkUrl === 'https://www.exemple.fr/portes-ouvertes')) fail('Bannière non enregistrée');
  await waitPreview([['+', 'Conservatoire']]);
  if ((await page.locator('#tpl-assign').count()) !== 1) fail('Bouton « Affecter cette signature » en double');
  await page.screenshot({ path: shots + '/ux-modeles-enregistre.png' });
  await page.click('#tpl-next #tpl-assign');
  await page.waitForFunction((tid) => location.hash === '#/rules?nouvelle=1&modele=' + tid, id);
  await page.waitForSelector('#back-link .back-chip:has-text("Retour")');

  // ---------- catalogue : nouveau modèle, puis affectation future (campagne) ----------
  await page.goto(base + '#/templates');
  const created = page.locator('.tpl-card[data-template="' + id + '"]');
  await created.waitFor();
  if (!(await created.innerText()).includes('Affecté à personne')) fail('Utilisation du nouveau modèle : ' + await created.innerText());
  if (/Jamais publié/.test(await created.innerText())) fail('État affiché alors que rien n\'est à publier (modèle affecté à personne)');
  const today = (await call('GET', '/api/templates/' + encodeURIComponent(id) + '/usage')).data.today;
  const day = (offset) => { const d = new Date(today + 'T12:00:00Z'); d.setUTCDate(d.getUTCDate() + offset); return d.toISOString().slice(0, 10); };
  const rules = (await call('GET', '/api/rules')).data.rules;
  rules.unshift({ name: 'Portes ouvertes Ventes', priority: 1, enabled: true, target: { kind: 'Group', value: 'Ventes' }, exclusions: [], action: 'ApplyTemplate', templateId: id, lock: 'Enforced', validFrom: day(10), validUntil: day(24) });
  rules.forEach((r, i) => { r.priority = i + 1; });
  if ((await call('PUT', '/api/rules', rules)).status !== 200) fail('Affectation refusée');
  await page.reload();
  await created.waitFor();
  const future = await created.innerText();
  if (!future.includes('Personne aujourd\'hui') || !/ · 2 à partir du \d/.test(future)) fail('Utilisation future : ' + future);
  await page.screenshot({ path: shots + '/ux-modeles-catalogue-apres.png', fullPage: true });

  // Modèle déjà utilisé : l'éditeur le dit en une ligne sous le titre ; « Détails » : qui sera touché, affectations,
  // bénéficiaires, « Affecter cette signature ».
  await page.goto(base + '#/templates/classique');
  await page.waitForSelector('#tpl-impact summary:has-text("Utilisé par 3 personnes")');
  if (await page.isVisible('#tpl-impact .tpl-usage-body')) fail('Détails d\'utilisation dépliés d\'office');
  await page.click('#tpl-impact summary');
  await page.waitForSelector('#tpl-impact .tpl-usage-body:has-text("Vos modifications enregistrées seront envoyées à 3 personnes")');
  await page.waitForSelector('#tpl-impact a:has-text("Affectation « Tous les utilisateurs »")');
  await page.waitForSelector('#tpl-impact a:has-text("Voir les 3 bénéficiaires")');
  await page.waitForSelector('#tpl-impact #tpl-impact-assign');

  // ---------- tablette : onglets « Modifier / Aperçu », bloc sélectionné conservé ----------
  await page.setViewportSize({ width: 820, height: 1180 });
  await page.goto(base + '#/templates/' + encodeURIComponent(id));
  await page.waitForSelector('.block-card[data-type="banner"]');
  if (!(await page.isVisible('#tpl-tab-preview')) || await page.isVisible('#tpl-preview-pane')) fail('Onglets tablette absents');
  await page.locator('.block-card[data-type="banner"] .block-toggle').click();
  await noOverflow('éditeur tablette');
  await page.screenshot({ path: shots + '/ux-modeles-tablette-modifier.png' });
  await page.click('#tpl-tab-preview');
  await page.waitForSelector('#tpl-preview-pane', { state: 'visible' });
  if (await page.isVisible('#tpl-edit-pane')) fail('Volet « Modifier » encore visible');
  await waitPreview([['+', 'Portes ouvertes']]).catch(() => {});
  await page.screenshot({ path: shots + '/ux-modeles-tablette-apercu.png' });
  await page.click('#tpl-tab-edit');
  await page.waitForSelector('.block-card[data-type="banner"].selected');
  await page.goto(base + '#/templates');
  await page.waitForSelector('.tpl-card');
  await noOverflow('catalogue tablette');
  await page.screenshot({ path: shots + '/ux-modeles-tablette-catalogue.png', fullPage: true });

  // ---------- annuaire volumineux : catalogue et aperçu restent utilisables ----------
  await page.setViewportSize({ width: 1440, height: 900 });
  let csv = 'Adresse e-mail;Prénom;Nom;Service;Groupes\r\n';
  for (let i = 0; i < 3000; i++) csv += 'personne' + i + '@exemple.fr;Prénom' + i + ';Nom' + i + ';' + (i % 3 ? 'Conservatoire' : 'Ventes') + ';' + (i % 3 ? 'Conservatoire' : 'Ventes') + '\r\n';
  if ((await call('POST', '/api/directory/import', null, csv)).status !== 200) fail('Import de l\'annuaire volumineux');
  await page.goto(base + '#/home');
  await page.waitForSelector('#view h1');
  let start = Date.now();
  await page.goto(base + '#/templates');
  await page.waitForSelector('.tpl-card[data-template="commercial"] .tpl-count-link:has-text("1000 personnes")');
  const catalogueMs = Date.now() - start;
  start = Date.now();
  await page.goto(base + '#/templates/classique');
  await page.waitForSelector('.block-card');
  await page.fill('#tpl-preview-search', 'Nom2999');
  await waitPreview([['+', 'Prénom2999 Nom2999']]);
  const editorMs = Date.now() - start;
  // Liste de « Aperçu pour… » sans recherche : 3 profils d'essai et 300 noms au plus (la recherche couvre tout l'annuaire).
  await page.keyboard.press('Escape');
  if ((await page.inputValue('#tpl-preview-search')) !== 'Prénom2999 Nom2999') fail('« Aperçu pour… » n\'affiche pas la personne choisie');
  await page.locator('#tpl-preview-search').blur();
  await page.click('#tpl-preview-search');
  const options = await page.locator('#tpl-preview-list [role="option"]').count();
  if (options > 400 || options < 300) fail('Nombre d\'options dans « Aperçu pour… » : ' + options);
  // Clavier : flèche bas puis Entrée choisit le premier profil d'essai (« Nom long »).
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('Enter');
  await waitPreview([['+', 'Marie-Christine de La Rochefoucauld-Montmorency']]);
  if ((await page.inputValue('#tpl-preview-search')) !== 'Profil d\'essai : Nom long') fail('Choix au clavier dans « Aperçu pour… »');
  if (catalogueMs > 8000 || editorMs > 8000) fail('Annuaire volumineux trop lent : catalogue ' + catalogueMs + ' ms, éditeur ' + editorMs + ' ms');

  await browser.close();
  if (errors.length) fail('Erreurs console : ' + errors.join(' | '));
  console.log('Parcours modèles (UX) : OK — catalogue ' + catalogueMs + ' ms, éditeur ' + editorMs + ' ms avec 3 000 personnes');
})().catch((e) => { console.error(e); process.exit(1); });
