// Parcours de l'éditeur des signatures dans Chromium (Playwright requis) — fonctions avancées gardées au second niveau :
// colonnes, logo du PC, affichage sous condition, réseaux sociaux, bannière, duplication, glisser-déposer, formats
// d'aperçu, erreurs, enregistrement. (Éditeur en deux volets ; le parcours « communication » complet est dans
// ux-modeles.cjs.)
// Usage : node tests/e2e/editeur.cjs http://127.0.0.1:5092/ <dossier captures>  (console neuve, données de démonstration)
const { chromium } = require('playwright');
const zlib = require('zlib');

// Éditeur : la mise en page détaillée (liste des éléments) est repliée ; on l'ouvre comme le ferait un utilisateur.
const openDetail = async (page) => {
  await page.waitForSelector('#tpl-structure-fold > summary');
  if ((await page.getAttribute('#tpl-structure-fold', 'open')) === null) await page.click('#tpl-structure-fold > summary');
  await page.waitForSelector('.block-card');
};

// PNG uni de la taille voulue : un vrai fichier que le navigateur sait afficher.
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
  const page = await browser.newPage({ viewport: { width: 1360, height: 900 } });
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(e.message));
  const call = async (method, path, body) => {
    const r = await fetch(new URL(path, base), { method, headers: { 'Content-Type': 'application/json', 'X-SigMgr-Csrf': '1' }, body: body ? JSON.stringify(body) : undefined });
    return { status: r.status, data: await r.json().catch(() => null) };
  };
  const waitPreview = (predicate) => page.waitForFunction((src) => {
    const f = document.querySelector('#tpl-preview-box iframe.preview-frame');
    const text = f && f.contentDocument && f.contentDocument.body ? f.contentDocument.body.innerText : '';
    return src.every(([kind, value]) => (kind === '+' ? text.includes(value) : !text.includes(value)));
  }, predicate, { timeout: 8000 });
  const top = () => page.locator('.block-list[data-depth="0"] > .block-card');
  const open = async (card) => { if (!(await card.evaluate((c) => c.classList.contains('selected')))) await card.locator(':scope > .block-head .block-toggle').click(); };
  // « Ajouter un bloc » : un bouton qui ouvre la liste des blocs (chantier S1).
  const add = async (type) => { await page.click('#tpl-add-block'); await page.click('button[data-add="' + type + '"]'); };
  // Tailles, couleurs, lien et affichage sous condition : dans « Plus d'options » du bloc ouvert.
  const more = async (card) => { const d = card.locator(':scope > .block-body > details.block-advanced'); if (!(await d.evaluate((e) => e.open))) await d.locator(':scope > summary').click(); };
  const previewFor = async (value) => { await page.click('#tpl-preview-search'); await page.click('#tpl-preview-list [data-value="' + value + '"]'); };

  // ---------- liste : duplication par le menu, renommage, suppression ----------
  await page.goto(base + '#/templates');
  const classic = page.locator('.tpl-card[data-template="classique"]');
  await classic.waitFor();
  if (/null|undefined/.test(await page.locator('#view').innerText())) fail('« null » affiché dans la liste');
  await classic.locator('.tpl-menu-button').click();
  await classic.locator('[role="menuitem"]:has-text("Dupliquer")').click();
  await page.waitForFunction(() => /^#\/templates\/t-/.test(location.hash));
  await page.waitForSelector('h1:has-text("Copie de Signature classique")');
  const copyId = decodeURIComponent((await page.evaluate(() => location.hash)).split('/')[2]);
  await page.goto(base + '#/templates');
  const copy = page.locator('.tpl-card[data-template="' + copyId + '"]');
  await copy.locator('.tpl-menu-button').click();
  await copy.locator('[role="menuitem"]:has-text("Renommer")').click();
  await page.fill('dialog input[type="text"]', 'Signature salon');
  await page.keyboard.press('Enter');
  await page.waitForSelector('.tpl-card h3:has-text("Signature salon")');
  if (!(await page.locator('.tpl-card[data-template="' + copyId + '"]').innerText()).includes('Pas encore utilisée')) fail('Usage de la copie incorrect');
  await page.locator('.tpl-card[data-template="' + copyId + '"] .tpl-menu-button').click();
  await page.locator('.tpl-card[data-template="' + copyId + '"] [role="menuitem"]:has-text("Supprimer")').click();
  await page.click('dialog button:has-text("Annuler")');
  await page.locator('.tpl-card[data-template="' + copyId + '"] .tpl-menu-button').click();
  await page.locator('.tpl-card[data-template="' + copyId + '"] [role="menuitem"]:has-text("Supprimer")').click();
  await page.click('dialog button.danger-solid:has-text("Supprimer")');
  await page.waitForSelector('.tpl-card[data-template="' + copyId + '"]', { state: 'detached' });
  if ((await call('GET', '/api/templates')).data.length !== 3) fail('Copie non supprimée');

  // ---------- éditeur : signature vierge ----------
  await page.goto(base + '#/templates/nouveau?depart=vierge&nom=Campagne%20salon');
  await openDetail(page);

  // « Ajouter un bloc » : la liste des blocs est fermée tant qu'on ne la demande pas ; elle s'ouvre et se ferme au clavier.
  if (await page.isVisible('button[data-add="text"]')) fail('La liste des blocs ne doit pas être affichée d\'office');
  await page.focus('#tpl-add-block');
  await page.keyboard.press('ArrowDown');
  await page.waitForFunction(() => document.activeElement && document.activeElement.dataset.add === 'image');
  await page.keyboard.press('Escape');
  if (!(await page.evaluate(() => document.activeElement && document.activeElement.id === 'tpl-add-block'))) fail('Échap ne rend pas le focus à « Ajouter un bloc »');

  // Bloc « Colonnes » : la colonne 1 reçoit un logo du PC, la colonne 2 un texte conditionnel.
  await add('columns');
  const columns = page.locator('.block-list[data-depth="0"] > .block-card[data-type="columns"]');
  await columns.locator('input[aria-label^="Largeur de la colonne 1"]').fill('110');
  await columns.locator('select[aria-label="Alignement vertical de la colonne 1"]').selectOption('Middle');
  await columns.locator('select[aria-label="Ajouter un bloc dans cette colonne"]').first().selectOption('image');
  const logo = columns.locator('.tpl-column').first().locator('.block-card[data-type="image"]');
  await logo.locator('input[type="file"]').setInputFiles({ name: 'logo.png', mimeType: 'image/png', buffer: png(300, 300) });
  await logo.locator('img.thumb').waitFor();
  const size = await logo.locator('input[type="number"]').evaluateAll((inputs) => inputs.map((i) => i.value));
  if (size[0] !== '200' || size[1] !== '200') fail('Taille du logo non ajustée : ' + size.join('×'));
  await more(logo);
  await logo.locator('input[type="number"]').first().fill('90');
  await logo.locator('input[type="number"]').nth(1).fill('90');

  // Clavier : le texte {{displayName}} de la colonne 1 passe dans la colonne 2 (flèche droite sur la poignée), puis remonte.
  await columns.locator('.tpl-column').first().locator('.block-card[data-type="text"] .block-handle').focus();
  await page.keyboard.press('ArrowRight');
  await page.waitForFunction(() => {
    const cols = document.querySelectorAll('.block-card[data-type="columns"] .tpl-column');
    return cols.length === 2 && cols[1].querySelectorAll('.block-card').length === 2 && cols[0].querySelectorAll('.block-card').length === 1;
  });
  await page.keyboard.press('ArrowUp');
  await page.waitForFunction(() => document.querySelectorAll('.block-card[data-type="columns"] .tpl-column')[1].querySelector('.block-card').dataset.type === 'text');
  await page.waitForFunction(() => document.querySelector('.tpl-sr-only[aria-live]').textContent.includes('position 1'), null, { timeout: 3000 })
    .catch(() => fail('Déplacement non annoncé aux lecteurs d\'écran'));

  // Affichage sous condition (réglage avancé) : « Équipe commerciale » seulement si le service vaut Ventes.
  const column2 = page.locator('.block-card[data-type="columns"] .tpl-column').nth(1);
  await column2.locator('select[aria-label="Ajouter un bloc dans cette colonne"]').selectOption('text');
  const conditional = column2.locator('.block-card[data-type="text"]').last();
  await conditional.locator('textarea').fill('Équipe commerciale');
  await conditional.locator('details.block-advanced > summary').click();
  await conditional.locator('select[aria-label="Quand afficher ce bloc"]').selectOption('if');
  await conditional.locator('input[aria-label="Valeur de la condition 1"]').fill('Ventes');
  await page.waitForFunction(() => {
    const p = document.querySelector('.block-card.selected .tpl-hidden-reason');
    return p && !p.hidden && p.textContent.includes('le service vaut « Ventes »') && p.textContent.includes('pour Alice Martin');
  }, null, { timeout: 8000 });

  // Réseaux sociaux (texte + une icône ajoutée par l'utilisateur) et bannière.
  await add('social');
  const social = page.locator('.block-list[data-depth="0"] > .block-card[data-type="social"]');
  await social.locator('input[aria-label="Adresse du lien 1"]').fill('https://www.linkedin.com/company/exemple');
  await social.locator('button:has-text("+ Ajouter un réseau")').click();
  await social.locator('select[aria-label="Réseau 2"]').selectOption('YouTube');
  await social.locator('input[aria-label="Adresse du lien 2"]').fill('https://www.youtube.com/@exemple');
  await social.locator('.tpl-social-item').first().locator('input[type="file"]').setInputFiles({ name: 'in.png', mimeType: 'image/png', buffer: png(64, 64, [10, 102, 194]) });
  await social.locator('img.tpl-icon').waitFor();

  await add('banner');
  const banner = page.locator('.block-list[data-depth="0"] > .block-card[data-type="banner"]');
  await banner.locator('input[type="file"]').setInputFiles({ name: 'salon.png', mimeType: 'image/png', buffer: png(1200, 240, [192, 57, 43]) });
  await banner.locator('img.thumb').waitFor();
  const bannerSize = await banner.locator('input[type="number"]').evaluateAll((inputs) => inputs.map((i) => i.value));
  if (bannerSize[0] !== '600' || bannerSize[1] !== '120') fail('Taille de la bannière non ajustée : ' + bannerSize.join('×'));
  await banner.locator('input[placeholder^="Ex. : Portes ouvertes"]').fill('Salon 2027 : stand B12');
  await banner.locator('input[placeholder="https://www.votre-site.fr/evenement"]').fill('https://www.exemple.fr/salon');

  // Le premier bloc (« {{displayName}} ») est dupliqué puis supprimé, avec annulation (boutons du bloc ouvert).
  await open(top().first());
  await top().first().locator(':scope > .block-head button[aria-label^="Dupliquer"]').click();
  if ((await top().count()) !== 5) fail('Duplication du bloc');
  await open(top().nth(1));
  await top().nth(1).locator(':scope > .block-head button[aria-label^="Supprimer"]').click();
  await page.click('button:has-text("Annuler la suppression")');
  if ((await top().count()) !== 5) fail('Annulation de la suppression');
  await open(top().nth(1));
  await top().nth(1).locator(':scope > .block-head button[aria-label^="Supprimer"]').click();
  if ((await top().count()) !== 4) fail('Suppression du bloc');

  // Glisser-déposer (poignée de chaque bloc, ouvert ou non) : la bannière remonte avant les réseaux sociaux.
  await open(top().first());
  await banner.locator(':scope > .block-head .block-handle').dragTo(social, { targetPosition: { x: 60, y: 6 } });
  const order = await page.$$eval('.block-list[data-depth="0"] > .block-card', (cards) => cards.map((c) => c.dataset.type));
  if (order.join(',') !== 'text,columns,banner,social') fail('Ordre après glisser-déposer : ' + order.join(','));

  // Aperçu : Alice (pas de mention Ventes), puis Bruno (mention), téléphone et version texte.
  await page.waitForSelector('#tpl-issues .tpl-ok', { timeout: 8000 });
  await waitPreview([['+', 'Alice Martin'], ['-', 'Équipe commerciale'], ['+', 'YouTube']])
    .catch(async () => fail('Aperçu non actualisé : ' + (await page.locator('#tpl-preview-box').innerText()).slice(0, 400) + ' | ' + (await page.locator('#tpl-issues').innerText())));
  const html = await page.frameLocator('#tpl-preview-box iframe.preview-frame').locator('body').innerHTML();
  if (!/src="\/api\/assets\/[0-9a-f]{32}\.png" alt="Salon 2027 : stand B12" width="600" height="120"/.test(html)) fail('Bannière absente de l\'aperçu');
  if (!/alt="LinkedIn" width="20" height="20"/.test(html) || !html.includes('>YouTube</a>')) fail('Réseaux sociaux absents de l\'aperçu');
  if (!html.includes('width="110"')) fail('Largeur de colonne absente');
  await page.screenshot({ path: shots + '/editeur-modele.png', fullPage: true });
  await previewFor('p:bruno.leroy@exemple.fr');
  await waitPreview([['+', 'Bruno Leroy'], ['+', 'Équipe commerciale']]);
  await page.click('button[data-preview-mode="phone"]');
  const phoneWidth = await page.locator('.tpl-phone iframe.preview-frame').evaluate((f) => f.getBoundingClientRect().width);
  if (phoneWidth > 360) fail('Aperçu téléphone trop large : ' + phoneWidth);
  await page.screenshot({ path: shots + '/editeur-telephone.png', fullPage: false });
  await page.click('button[data-preview-mode="text"]');
  const text = await page.locator('pre.preview-text').innerText();
  for (const expected of ['Bruno Leroy', 'Équipe commerciale', 'LinkedIn (https://www.linkedin.com/company/exemple) | YouTube (https://www.youtube.com/@exemple)', 'Salon 2027 : stand B12 (https://www.exemple.fr/salon)']) {
    if (!text.includes(expected)) fail('Version texte : « ' + expected + ' » manquant\n' + text);
  }
  await page.click('button[data-preview-mode="desktop"]');

  // Erreur claire, rattachée au bloc : valeur de condition vidée → erreur cliquable qui rouvre le bloc.
  await open(conditional);
  await conditional.locator('details.block-advanced[open] input[aria-label="Valeur de la condition 1"]').fill('');
  const issue = page.locator('#tpl-issues .tpl-issue-link:has-text("indiquez la valeur à comparer")');
  await issue.waitFor({ timeout: 8000 });
  if (!(await issue.innerText()).includes('Bloc 2, colonne 2, bloc 3 (Texte)')) fail('Emplacement de l\'erreur peu lisible : ' + await issue.innerText());
  await page.waitForSelector('.block-card.has-error[data-key="2/2/3"]');
  await top().first().locator(':scope > .block-head .block-toggle').click();
  await issue.click();
  await page.waitForSelector('.block-card.selected[data-key="2/2/3"]');
  await page.locator('.block-card.selected[data-key="2/2/3"] input[aria-label="Valeur de la condition 1"]').fill('Ventes');
  await page.waitForSelector('#tpl-issues .tpl-ok');

  // Enregistrement au clavier (Ctrl+S) : le brouillon devient une signature ; relecture côté serveur.
  await page.keyboard.press('Control+s');
  await page.waitForFunction(() => /^#\/templates\/t-/.test(location.hash));
  await page.waitForSelector('#tpl-next:has-text("créé")');
  const id = decodeURIComponent((await page.evaluate(() => location.hash)).split('/')[2]);
  const saved = (await call('GET', '/api/templates/' + encodeURIComponent(id))).data;
  if (saved.name !== 'Campagne salon') fail('Nom non enregistré');
  if (saved.blocks.map((b) => b.type).join(',') !== 'text,columns,banner,social') fail('Blocs non enregistrés : ' + saved.blocks.map((b) => b.type));
  const cond = saved.blocks[1].columns[1].blocks[2].conditions[0];
  if (cond.field !== 'department' || cond.operator !== 'EqualsValue' || cond.value !== 'Ventes') fail('Condition non enregistrée');
  if (!/^asset:[0-9a-f]{32}\.png$/.test(saved.blocks[3].items[0].iconSource)) fail('Icône non enregistrée');

  // Quitter par le menu avec des modifications : la console propose d'enregistrer. Le nom est dans « Nom et police »,
  // replié par défaut (son résumé montre la police) ; les couleurs sont dans les réglages rapides.
  if (await page.isVisible('#tpl-name')) fail('« Nom et police » devrait être replié');
  if (!(await page.isVisible('#tpl-quick-color-accentColor'))) fail('Couleurs absentes des réglages rapides');
  if (!(await page.locator('#tpl-style > summary').innerText()).includes('Arial, 13 px')) fail('Résumé de la police absent');
  await page.click('#tpl-style > summary');
  await page.fill('#tpl-name', 'Campagne salon 2027');
  await page.waitForSelector('#tpl-dirty:not([hidden])');
  await page.click('.nav-item[data-view="rules"]');
  await page.waitForSelector('dialog:has-text("ne sont pas enregistrées")');
  await page.click('dialog button[data-choice="save"]');
  await page.waitForFunction(() => location.hash === '#/rules');
  if ((await call('GET', '/api/templates/' + encodeURIComponent(id))).data.name !== 'Campagne salon 2027') fail('Enregistrement en quittant absent');

  // La signature est utilisée dès que des destinataires la reçoivent ; miniature visible dans la liste.
  const rules = (await call('GET', '/api/rules')).data.rules;
  rules.push({ name: 'Salon', priority: 8, enabled: true, target: { kind: 'Group', value: 'Ventes' }, exclusions: [], action: 'ApplyTemplate', templateId: id, lock: 'Enforced' });
  if ((await call('PUT', '/api/rules', rules)).status !== 200) fail('Destinataires refusés');
  await page.goto(base + '#/templates');
  const card = page.locator('.tpl-card[data-template="' + id + '"]');
  await card.waitFor();
  const usage = await card.innerText();
  if (!usage.includes('Prévue pour 2 personnes') || !usage.includes('Prête à envoyer')) fail('Usage après le choix des destinataires : ' + usage);
  if ((await card.locator('[role="menuitem"][data-rule]:has-text("Destinataires : Le groupe Ventes reçoit la signature « Campagne salon 2027 »")').count()) !== 1) fail('Destinataires absents du menu « ⋯ »');
  await page.screenshot({ path: shots + '/editeur-liste-apres.png', fullPage: true });

  // Petit écran : la page ne déborde pas horizontalement.
  await page.setViewportSize({ width: 820, height: 900 });
  await page.goto(base + '#/templates/' + encodeURIComponent(id));
  await openDetail(page);
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  if (overflow > 2) fail('Débordement horizontal sur petit écran : ' + overflow + ' px');

  await browser.close();
  if (errors.length) fail('Erreurs console : ' + errors.join(' | '));
  console.log('Parcours éditeur : OK');
})().catch((e) => { console.error(e); process.exit(1); });
