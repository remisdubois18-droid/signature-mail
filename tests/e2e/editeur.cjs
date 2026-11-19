// Parcours de l'éditeur de modèles (chantier C) dans Chromium (Playwright requis).
// Usage : node tests/e2e/editeur.cjs http://127.0.0.1:5092/ <dossier captures>  (console neuve, données de démonstration)
const { chromium } = require('playwright');
const zlib = require('zlib');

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
  // Attend que le texte de l'aperçu vérifie « predicate » (fonction exécutée dans la page).
  const waitPreview = (predicate) => page.waitForFunction((src) => {
    const f = document.querySelector('iframe.preview-frame');
    const text = f && f.contentDocument && f.contentDocument.body ? f.contentDocument.body.innerText : '';
    return src.every(([kind, value]) => (kind === '+' ? text.includes(value) : !text.includes(value)));
  }, predicate, { timeout: 8000 });

  // ---------- liste : miniatures, usage, renommer, dupliquer, supprimer ----------
  await page.goto(base + '#/templates');
  await page.waitForSelector('.tpl-card');
  const classic = page.locator('.tpl-card[data-template="classique"]');
  if (!(await classic.innerText()).includes('Utilisé par la règle « Tous les utilisateurs » · 3 personnes aujourd\'hui')) fail('Usage du modèle classique absent');
  await page.waitForFunction(() => {
    const f = document.querySelector('.tpl-card[data-template="classique"] iframe');
    return Boolean(f && f.contentDocument && f.contentDocument.body && f.contentDocument.body.innerText.includes('Alice Martin'));
  }, null, { timeout: 8000 });
  if (/null/.test(await page.locator('.tpl-grid').innerText())) fail('« null » affiché dans la liste');
  await page.screenshot({ path: shots + '/editeur-liste.png', fullPage: true });

  // Suppression refusée : le modèle sert à une règle (message, sans appel destructeur).
  await page.locator('.tpl-card[data-template="commercial"] button:has-text("Supprimer")').click();
  await page.waitForSelector('text=Choisissez un autre modèle dans ces règles');

  // Dupliquer → ouvre la copie ; retour à la liste ; renommer la copie ; la supprimer avec confirmation.
  await classic.locator('button:has-text("Dupliquer")').click();
  await page.waitForFunction(() => /^#\/templates\/t-/.test(location.hash));
  await page.waitForSelector('text=Modifier le modèle « Copie de Signature classique »');
  const copyId = decodeURIComponent((await page.evaluate(() => location.hash)).split('/')[2]);
  await page.goto(base + '#/templates');
  const copy = page.locator('.tpl-card[data-template="' + copyId + '"]');
  await copy.locator('button:has-text("Renommer")').click();
  await copy.locator('input[aria-label="Nouveau nom du modèle"]').fill('Signature salon');
  await copy.locator('input[aria-label="Nouveau nom du modèle"]').press('Enter');
  await page.waitForSelector('text=Modèle renommé.');
  const renamed = copy;
  await page.waitForSelector('.tpl-card h2:has-text("Signature salon")');
  if (!(await renamed.innerText()).includes('Utilisé par aucune règle · 0 personne aujourd\'hui')) fail('Usage de la copie incorrect');
  await renamed.locator('button:has-text("Supprimer")').click();
  await renamed.locator('.tpl-confirm button:has-text("Annuler")').click();
  await renamed.locator('button:has-text("Supprimer")').click();
  await renamed.locator('.tpl-confirm button:has-text("Supprimer")').click();
  await page.waitForSelector('text=Modèle supprimé.');
  if ((await call('GET', '/api/templates')).data.length !== 3) fail('Copie non supprimée');

  // ---------- éditeur : nouveau modèle ----------
  await page.click('button:has-text("Nouveau modèle")');
  await page.waitForSelector('text=Modifier le modèle « Nouveau modèle »');
  const id = decodeURIComponent((await page.evaluate(() => location.hash)).split('/')[2]);
  await page.fill('#tpl-name', 'Campagne salon');

  // Bloc « Colonnes » : la colonne 1 reçoit un logo du PC, la colonne 2 un texte conditionnel.
  await page.click('button[data-add="columns"]');
  const columns = page.locator('.block-list[data-depth="0"] > .block-card[data-type="columns"]');
  await columns.locator('input[aria-label^="Largeur de la colonne 1"]').fill('110');
  await columns.locator('select[aria-label="Alignement vertical de la colonne 1"]').selectOption('Middle');
  await columns.locator('select[aria-label="Ajouter un bloc dans cette colonne"]').first().selectOption('image');
  const logo = columns.locator('.tpl-column').first().locator('.block-card[data-type="image"]');
  await logo.locator('input[type="file"]').setInputFiles({ name: 'logo.png', mimeType: 'image/png', buffer: png(300, 300) });
  await logo.locator('img.thumb').waitFor();
  const size = await logo.locator('input[type="number"]').evaluateAll((inputs) => inputs.map((i) => i.value));
  if (size[0] !== '200' || size[1] !== '200') fail('Taille du logo non ajustée : ' + size.join('×'));
  await logo.locator('input[type="number"]').first().fill('90');
  await logo.locator('input[type="number"]').nth(1).fill('90');

  // Clavier : le texte {{displayName}} de la colonne 1 passe dans la colonne 2 (flèche droite sur la poignée).
  const firstText = columns.locator('.tpl-column').first().locator('.block-card[data-type="text"] .block-handle');
  await firstText.focus();
  await page.keyboard.press('ArrowRight');
  await page.waitForFunction(() => {
    const cols = document.querySelectorAll('.block-card[data-type="columns"] .tpl-column');
    return cols.length === 2 && cols[1].querySelectorAll('.block-card').length === 2 && cols[0].querySelectorAll('.block-card').length === 1;
  });
  // … puis remonte en tête de la colonne 2 (flèche haut).
  await page.keyboard.press('ArrowUp');
  await page.waitForFunction(() => document.querySelectorAll('.block-card[data-type="columns"] .tpl-column')[1].querySelector('.block-card').dataset.type === 'text');
  await page.waitForFunction(() => document.querySelector('.tpl-sr-only').textContent.includes('position 1'), null, { timeout: 3000 })
    .catch(() => fail('Déplacement non annoncé aux lecteurs d\'écran'));

  // Affichage conditionnel : « Équipe commerciale » seulement si le service vaut Ventes.
  const column2 = page.locator('.block-card[data-type="columns"] .tpl-column').nth(1);
  await column2.locator('select[aria-label="Ajouter un bloc dans cette colonne"]').selectOption('text');
  const conditional = column2.locator('.block-card[data-type="text"]').last();
  await conditional.locator('textarea').fill('Équipe commerciale');
  await conditional.locator('select[aria-label="Quand afficher ce bloc"]').selectOption('if');
  await conditional.locator('input[aria-label="Valeur de la condition 1"]').fill('Ventes');
  await page.waitForSelector('text=Masqué pour Alice Martin');

  // Réseaux sociaux (texte + une icône ajoutée par l'utilisateur) et bannière.
  await page.click('button[data-add="social"]');
  const social = page.locator('.block-list[data-depth="0"] > .block-card[data-type="social"]');
  await social.locator('input[aria-label="Adresse du lien 1"]').fill('https://www.linkedin.com/company/exemple');
  await social.locator('button:has-text("+ Ajouter un réseau")').click();
  await social.locator('select[aria-label="Réseau 2"]').selectOption('YouTube');
  await social.locator('input[aria-label="Adresse du lien 2"]').fill('https://www.youtube.com/@exemple');
  await social.locator('.tpl-social-item').first().locator('input[type="file"]').setInputFiles({ name: 'in.png', mimeType: 'image/png', buffer: png(64, 64, [10, 102, 194]) });
  await social.locator('img.tpl-icon').waitFor();

  await page.click('button[data-add="banner"]');
  const banner = page.locator('.block-list[data-depth="0"] > .block-card[data-type="banner"]');
  await banner.locator('input[type="file"]').setInputFiles({ name: 'salon.png', mimeType: 'image/png', buffer: png(1200, 240, [192, 57, 43]) });
  await banner.locator('img.thumb').waitFor();
  const bannerSize = await banner.locator('input[type="number"]').evaluateAll((inputs) => inputs.map((i) => i.value));
  if (bannerSize[0] !== '600' || bannerSize[1] !== '120') fail('Taille de la bannière non ajustée : ' + bannerSize.join('×'));
  await banner.locator('input[placeholder^="Ex. : Retrouvez-nous"]').fill('Salon 2027 : stand B12');
  await banner.locator('input[placeholder="https://www.votre-site.fr/evenement"]').fill('https://www.exemple.fr/salon');

  // Le premier bloc (« {{displayName}} » du modèle neuf) est dupliqué puis supprimé, avec annulation.
  const first = page.locator('.block-list[data-depth="0"] > .block-card').first();
  await first.locator('button[aria-label^="Dupliquer"]').click();
  if ((await page.locator('.block-list[data-depth="0"] > .block-card').count()) !== 5) fail('Duplication du bloc');
  await page.locator('.block-list[data-depth="0"] > .block-card').nth(1).locator('button[aria-label^="Supprimer"]').click();
  await page.click('button:has-text("Annuler la suppression")');
  await page.locator('.block-list[data-depth="0"] > .block-card').nth(1).locator('button[aria-label^="Supprimer"]').click();
  if ((await page.locator('.block-list[data-depth="0"] > .block-card').count()) !== 4) fail('Suppression du bloc');

  // Glisser-déposer : la bannière remonte avant les réseaux sociaux.
  await page.click('button:has-text("Tout replier")');
  await banner.locator('.block-handle').dragTo(social, { targetPosition: { x: 60, y: 6 } });
  await page.click('button:has-text("Tout déplier")');
  const order = await page.$$eval('.block-list[data-depth="0"] > .block-card', (cards) => cards.map((c) => c.dataset.type));
  if (order.join(',') !== 'text,columns,banner,social') fail('Ordre après glisser-déposer : ' + order.join(','));

  // Aperçu : Alice (pas de mention Ventes), puis Bruno (mention), téléphone et version texte.
  await page.waitForSelector('text=Aucun problème détecté', { timeout: 8000 });
  await waitPreview([['+', 'Alice Martin'], ['-', 'Équipe commerciale']]);
  const html = await page.frameLocator('iframe.preview-frame').locator('body').innerHTML();
  if (!/src="\/api\/assets\/[0-9a-f]{32}\.png" alt="Salon 2027 : stand B12" width="600" height="120"/.test(html)) fail('Bannière absente de l\'aperçu');
  if (!/alt="LinkedIn" width="20" height="20"/.test(html) || !html.includes('>YouTube</a>')) fail('Réseaux sociaux absents de l\'aperçu');
  if (!html.includes('width="110"')) fail('Largeur de colonne absente');
  await page.screenshot({ path: shots + '/editeur-modele.png', fullPage: true });
  await page.selectOption('#tpl-preview-person', 'bruno.leroy@exemple.fr');
  await waitPreview([['+', 'Bruno Leroy'], ['+', 'Équipe commerciale']]);
  await page.waitForSelector('text=Affiché pour Bruno Leroy');
  await page.click('button[data-preview-mode="phone"]');
  const phoneWidth = await page.locator('.tpl-phone iframe.preview-frame').evaluate((f) => f.getBoundingClientRect().width);
  if (phoneWidth > 360) fail('Aperçu téléphone trop large : ' + phoneWidth);
  await page.screenshot({ path: shots + '/editeur-telephone.png', fullPage: false });
  await page.click('button[data-preview-mode="text"]');
  const text = await page.locator('pre.preview-text').innerText();
  for (const expected of ['Bruno Leroy', 'Équipe commerciale', 'LinkedIn (https://www.linkedin.com/company/exemple) | YouTube (https://www.youtube.com/@exemple)', 'Salon 2027 : stand B12 (https://www.exemple.fr/salon)']) {
    if (!text.includes(expected)) fail('Version texte : « ' + expected + ' » manquant\n' + text);
  }

  // Erreur claire, rattachée au bloc : valeur de condition vidée → message dans le bloc et « Voir le bloc ».
  await conditional.locator('input[aria-label="Valeur de la condition 1"]').fill('');
  await page.waitForSelector('.issues li.error:has-text("indiquez la valeur à comparer")');
  if (!(await page.locator('.issues li.error').first().innerText()).includes('Bloc 2 (Colonnes) › colonne 2 › bloc 3 (Texte)')) fail('Emplacement de l\'erreur peu lisible');
  await page.waitForSelector('.block-card.has-error[data-key="2/2/3"]');
  await conditional.locator('input[aria-label="Valeur de la condition 1"]').fill('Ventes');
  await page.waitForSelector('text=Aucun problème détecté');

  // Enregistrement au clavier (Ctrl+S), puis relecture côté serveur.
  if (await page.locator('text=Modifications non enregistrées').isHidden()) fail('Indicateur de modifications absent');
  await page.keyboard.press('Control+s');
  await page.waitForSelector('text=Modèle enregistré.');
  const saved = (await call('GET', '/api/templates/' + encodeURIComponent(id))).data;
  if (saved.name !== 'Campagne salon') fail('Nom non enregistré');
  if (saved.blocks.map((b) => b.type).join(',') !== 'text,columns,banner,social') fail('Blocs non enregistrés : ' + saved.blocks.map((b) => b.type));
  const cond = saved.blocks[1].columns[1].blocks[2].conditions[0];
  if (cond.field !== 'department' || cond.operator !== 'EqualsValue' || cond.value !== 'Ventes') fail('Condition non enregistrée');
  if (!/^asset:[0-9a-f]{32}\.png$/.test(saved.blocks[3].items[0].iconSource)) fail('Icône non enregistrée');

  // Quitter par le menu avec des modifications : enregistrement automatique.
  await page.fill('#tpl-name', 'Campagne salon 2027');
  await page.click('.nav-item[data-view="rules"]');
  await page.waitForSelector('text=enregistrées automatiquement');
  if ((await call('GET', '/api/templates/' + encodeURIComponent(id))).data.name !== 'Campagne salon 2027') fail('Enregistrement automatique absent');

  // Le modèle est utilisé dès qu'une règle le choisit ; miniature visible dans la liste.
  const rules = (await call('GET', '/api/rules')).data.rules;
  rules.push({ name: 'Salon', priority: 8, enabled: true, target: { kind: 'Group', value: 'Ventes' }, exclusions: [], action: 'ApplyTemplate', templateId: id, lock: 'Enforced' });
  if ((await call('PUT', '/api/rules', rules)).status !== 200) fail('Règle refusée');
  await page.goto(base + '#/templates');
  const card = page.locator('.tpl-card[data-template="' + id + '"]');
  await card.waitFor();
  const usage = await card.innerText();
  if (!usage.includes('« Salon »') || !usage.includes('2 personnes')) fail('Usage après règle : ' + usage);
  await page.screenshot({ path: shots + '/editeur-liste-apres.png', fullPage: true });

  // Petit écran : la page ne déborde pas horizontalement.
  await page.setViewportSize({ width: 820, height: 900 });
  await page.goto(base + '#/templates/' + encodeURIComponent(id));
  await page.waitForSelector('.block-card');
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  if (overflow > 2) fail('Débordement horizontal sur petit écran : ' + overflow + ' px');

  await browser.close();
  if (errors.length) fail('Erreurs console : ' + errors.join(' | '));
  console.log('Parcours éditeur : OK');
})().catch((e) => { console.error(e); process.exit(1); });
