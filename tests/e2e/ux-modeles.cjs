// Parcours « Signatures et bannières » (refonte, chantier R1) dans Chromium (Playwright requis).
// Usage : node tests/e2e/ux-modeles.cjs http://127.0.0.1:5092/ <dossier captures>  (console neuve, données de démonstration)
// Une personne de la communication découvre les trois façons d'agir (avant / après), crée une signature « Portes
// ouvertes » à partir de la disposition « Avec une bannière en bas », vérifie l'aperçu (profil sans mobile), utilise les
// réglages rapides (coordonnées, couleurs, logo, bannière) avec Annuler / Rétablir, corrige une erreur depuis
// « Vérifications », enregistre, puis « Choisir les destinataires ». Catalogue en deux familles, bannière sous un exemple
// de signature personnelle, menu au clavier, tablette, annuaire volumineux. Enregistrer n'envoie jamais rien aux PC.
const { chromium } = require('playwright');
const zlib = require('zlib');

// Éditeur : la mise en page détaillée (liste des éléments) et les réglages avancés sont repliés ; on les ouvre comme
// le ferait un utilisateur.
const openFold = async (page, id) => {
  await page.waitForSelector('#' + id + ' > summary');
  if ((await page.getAttribute('#' + id, 'open')) === null) await page.click('#' + id + ' > summary');
};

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
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'fr-FR' });
  const page = await context.newPage();
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error' && !/status of 409|status of 400/.test(m.text())) errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(e.message));
  const call = async (method, path, body, raw) => {
    const r = await fetch(new URL(path, base), { method, headers: raw ? { 'X-SigMgr-Csrf': '1' } : { 'Content-Type': 'application/json', 'X-SigMgr-Csrf': '1' }, body: raw || (body ? JSON.stringify(body) : undefined) });
    return { status: r.status, data: await r.json().catch(() => null) };
  };
  const templateCount = async () => (await call('GET', '/api/templates')).data.length;
  const previewHtml = () => page.evaluate(() => {
    const f = document.querySelector('#tpl-preview-box iframe.preview-frame');
    return f && f.contentDocument && f.contentDocument.body ? f.contentDocument.body.innerHTML : '';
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
  const forbidden = async (where) => {
    const text = await page.locator('#view').innerText();
    const found = text.match(/mod[eè]les?\b|affectation|publi(er|cation|é)|bénéficiaire|annuaire/i);
    if (found) fail('Mot à ne plus employer (« ' + found[0] + ' ») dans ' + where);
  };
  const primaryCount = () => page.locator('#view button.primary:visible, #view a.btn-link.primary:visible').count();

  // ---------- catalogue : trois façons d'agir, deux familles, utilisation réelle cliquable avec retour ----------
  await page.goto(base + '#/templates');
  const classic = page.locator('.tpl-card[data-template="classique"]');
  await classic.waitFor();
  await forbidden('le catalogue');
  // Les trois actions en haut (un seul bouton bleu : « Créer une signature ») ; « En ce moment » dit qui reçoit quoi ;
  // les explications « avant / après » sont repliées en bas.
  if ((await page.locator('#tpl-now li').count()) < 1) fail('« En ce moment » vide');
  if (await page.isVisible('.tpl-ways')) fail('Les explications doivent être repliées');
  await page.click('#tpl-how > summary');
  if ((await page.locator('.tpl-ways .tpl-way .ba').count()) !== 3) fail('Les trois façons d\'agir et leurs schémas avant / après');
  for (const title of ['Créer une signature', 'Ajouter une bannière', 'Retirer ou remplacer une image']) {
    if ((await page.locator('.tpl-way-title', { hasText: title }).count()) !== 1) fail('Explication absente : ' + title);
  }
  await page.click('#tpl-how > summary');
  if ((await page.getAttribute('#tpl-add-banner', 'href')) !== '#/banniere' || (await page.getAttribute('#tpl-replace-image', 'href')) !== '#/image') fail('Liens vers les assistants');
  if ((await primaryCount()) !== 1 || !(await page.isVisible('#tpl-create.primary'))) fail('Un seul bouton bleu attendu à l\'écran (« Créer une signature »)');
  if ((await page.locator('#tpl-famille-signatures .tpl-card').count()) !== 3) fail('Trois signatures de l\'organisation attendues');
  // Carte : état seulement s'il y a quelque chose à envoyer ; « Prévue pour » tant que ses destinataires ne sont pas partis.
  const card = await classic.innerText();
  if (!card.includes('Prête à envoyer') || !card.includes('Prévue pour 3 personnes')) fail('Carte de la signature classique : ' + card);
  await page.waitForFunction(() => {
    const f = document.querySelector('.tpl-card[data-template="classique"] iframe');
    return Boolean(f && f.contentDocument && f.contentDocument.body && f.contentDocument.body.innerText.includes('Alice Martin'));
  }, null, { timeout: 8000 });
  await page.screenshot({ path: shots + '/ux-modeles-catalogue.png', fullPage: true });
  await classic.locator('a.tpl-count-link').click();
  await page.waitForFunction(() => location.hash === '#/result/template:classique');
  await page.waitForSelector('#back-link .back-chip:has-text("Retour : Signatures et bannières")');
  await page.click('#back-link .back-chip');
  await page.waitForFunction(() => location.hash === '#/templates');
  await page.waitForSelector('.tpl-card[data-template="classique"]');

  // Menu « ⋯ » au clavier : flèche bas ouvre et sélectionne, Échap referme et rend le focus. Les destinataires qui
  // utilisent la signature y sont écrits en phrase (ils ouvrent « Destinataires et périodes », avec retour).
  const more = classic.locator('.tpl-menu-button');
  await more.focus();
  await page.keyboard.press('ArrowDown');
  // « Changer qui la reçoit » est un bouton visible de la carte ; le menu commence par « Voir qui la reçoit ».
  if ((await classic.locator('.tpl-who').innerText()) !== 'Changer qui la reçoit') fail('Bouton « Changer qui la reçoit » absent de la carte');
  await page.waitForFunction(() => document.activeElement && document.activeElement.getAttribute('role') === 'menuitem' && document.activeElement.textContent === 'Voir qui la reçoit');
  await page.keyboard.press('ArrowDown');
  if ((await page.evaluate(() => document.activeElement.textContent)) !== 'Destinataires : Tout le personnel reçoit la signature « Signature classique »') fail('Destinataires absents du menu : ' + await page.evaluate(() => document.activeElement.textContent));
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('ArrowDown');
  if ((await page.evaluate(() => document.activeElement.textContent)) !== 'Dupliquer') fail('Navigation au clavier dans le menu');
  await page.keyboard.press('End');
  if ((await page.evaluate(() => document.activeElement.textContent)) !== 'Supprimer…') fail('Touche Fin dans le menu');
  await page.keyboard.press('Escape');
  if (!(await more.evaluate((b) => b === document.activeElement && b.getAttribute('aria-expanded') === 'false'))) fail('Échap ne referme pas le menu');
  await more.click();
  await classic.locator('[role="menuitem"][data-rule]').click();
  await page.waitForFunction(() => location.hash.startsWith('#/rules?regle='));
  await page.waitForSelector('#back-link .back-chip:has-text("Retour")');
  await page.click('#back-link .back-chip');
  await page.waitForFunction(() => location.hash === '#/templates');
  await classic.waitFor();
  // Supprimer une signature choisie pour des destinataires : refus expliqué, avec lien vers ces destinataires.
  await classic.locator('.tpl-menu-button').click();
  await classic.locator('[role="menuitem"]:has-text("Supprimer")').click();
  await page.waitForSelector('dialog:has-text("Suppression impossible") a:has-text("Ouvrir « Tout le personnel reçoit la signature « Signature classique » »")');
  await page.keyboard.press('Escape');

  // ---------- création : dispositions de départ et « Vierge » ; fermer avant de confirmer ne crée rien ----------
  await page.click('#tpl-create');
  await page.waitForSelector('.tpl-create-dialog .tpl-starter[data-starter="banniere"]');
  const starters = await page.$$eval('.tpl-starter', (list) => list.map((s) => s.dataset.starter));
  if (starters.join(',') !== 'institutionnelle,compacte,banniere,vierge') fail('Dispositions de départ : ' + starters.join(','));
  // Une bannière sous la signature de chacun se crée avec « Ajouter une bannière » (lien dans la fenêtre).
  if ((await page.locator('.tpl-create-dialog .tpl-create-other a[href="#/banniere"]').count()) !== 1) fail('Lien « Ajouter une bannière » absent de la création');
  await page.waitForFunction(() => [...document.querySelectorAll('.tpl-starter iframe')].every((f) => f.contentDocument && f.contentDocument.body && (f.contentDocument.body.innerText.trim().length > 0 || f.contentDocument.body.querySelector('img'))));
  await page.screenshot({ path: shots + '/ux-modeles-creation.png' });
  await page.keyboard.press('Escape');
  await page.waitForSelector('.tpl-create-dialog', { state: 'detached' });
  if ((await templateCount()) !== 3) fail('Une signature a été créée en fermant la fenêtre');
  // Nom obligatoire, puis disposition « Avec une bannière en bas » choisie au clavier.
  await page.click('#tpl-create');
  await page.waitForSelector('.tpl-create-dialog');
  await page.focus('.tpl-starter-radio[value="institutionnelle"]');
  await page.keyboard.press('ArrowRight');
  await page.keyboard.press('ArrowRight');
  if (!(await page.isChecked('.tpl-starter-radio[value="banniere"]'))) fail('Choix de la disposition au clavier');
  await page.click('#tpl-create-continue');
  await page.waitForSelector('.tpl-create-dialog .field-error:has-text("Donnez un nom à la signature.")');
  await page.fill('#tpl-create-name', 'Portes ouvertes');
  await page.keyboard.press('Enter');
  await page.waitForFunction(() => location.hash.startsWith('#/templates/nouveau?') && location.hash.includes('depart=banniere'));
  await openFold(page, 'tpl-structure-fold');
  await page.waitForSelector('.block-card[data-type="banner"]');
  await page.waitForSelector('.tpl-state:has-text("Pas encore enregistrée")');
  if ((await templateCount()) !== 3) fail('Le brouillon a été créé avant « Enregistrer »');
  // Quitter le brouillon sans enregistrer : rien n'est créé.
  await page.click('.nav-item[data-view="directory"]');
  await page.waitForSelector('dialog:has-text("n\'est pas encore enregistrée")');
  await page.click('dialog button[data-choice="leave"]');
  await page.waitForFunction(() => location.hash === '#/directory');
  if ((await templateCount()) !== 3) fail('Le brouillon abandonné a été créé');

  // ---------- éditeur : signature « Portes ouvertes » ----------
  await page.goto(base + '#/templates/nouveau?depart=banniere&nom=Portes%20ouvertes');
  await page.waitForSelector('#tpl-quick-logo');
  // Ce qui apparaît dans la signature d'abord ; la mise en page détaillée et le type sont repliés.
  if (await page.isVisible('.block-card') || await page.isVisible('#tpl-placement')) fail('Mise en page détaillée et type doivent être repliés');
  await openFold(page, 'tpl-structure-fold');
  await openFold(page, 'tpl-advanced');
  await page.waitForSelector('.block-card[data-type="banner"]');
  await forbidden('l\'éditeur');
  // Type (réglages avancés) : deux choix clairs, chacun avec son « avant / après ».
  if ((await page.locator('#tpl-placement .tpl-type .ba').count()) !== 2 || !(await page.isChecked('#tpl-placement-Replace'))) fail('Type de signature et ses schémas');
  const types = await page.locator('#tpl-placement').innerText();
  for (const expected of ['Signature de l\'organisation', 'Remplace la signature de chacun', 'Ajout sous la signature de chacun', 'La signature personnelle est conservée']) {
    if (!types.includes(expected)) fail('Type : « ' + expected + ' » manquant');
  }
  // Un seul bloc ouvert à la fois.
  const banner = page.locator('.block-card[data-type="banner"]');
  await banner.locator('.block-toggle').click();
  if ((await page.locator('.block-card.selected').count()) !== 1 || (await page.locator('.block-body').count()) !== 1) fail('Plusieurs blocs ouverts');
  // La bannière de démonstration a déjà une miniature : attendre celle de la nouvelle image (envoi terminé).
  const thumbBefore = await banner.locator('img.thumb').getAttribute('src').catch(() => null);
  await banner.locator('input[type="file"]').setInputFiles({ name: 'portes-ouvertes.png', mimeType: 'image/png', buffer: png(1200, 240, [128, 30, 90]) });
  await page.waitForFunction((before) => {
    const img = document.querySelector('.block-card[data-type="banner"] img.thumb');
    return Boolean(img && img.getAttribute('src') !== before);
  }, thumbBefore, { timeout: 15000 });
  await banner.locator('input[placeholder^="Ex. : Portes ouvertes"]').fill('Portes ouvertes du Conservatoire — 1er au 15 mars');
  await banner.locator('input[placeholder="https://www.votre-site.fr/evenement"]').fill('https://www.exemple.fr/portes-ouvertes');
  await waitPreview([['+', 'Alice Martin']]);
  await page.waitForFunction(() => {
    const f = document.querySelector('#tpl-preview-box iframe');
    return Boolean(f && f.contentDocument && f.contentDocument.body && /alt="Portes ouvertes du Conservatoire/.test(f.contentDocument.body.innerHTML));
  }, null, { timeout: 15000 }).catch(async (e) => {
    // Diagnostic en CI (captures non consultables) : texte de remplacement réellement présent dans l'aperçu.
    const seen = await page.evaluate(() => {
      const frames = [...document.querySelectorAll('#tpl-preview-box iframe')];
      return {
        frames: frames.map((f) => [...((f.contentDocument && f.contentDocument.querySelectorAll('img')) || [])].map((i) => i.getAttribute('alt'))),
        champ: (document.querySelector('.block-card[data-type="banner"] input[placeholder^="Ex. : Portes ouvertes"]') || {}).value,
        rapide: (document.querySelector('#tpl-quick-banner [data-quick="banner:alt"]') || {}).value,
        miniature: (document.querySelector('.block-card[data-type="banner"] img.thumb') || {}).src,
        dialogue: ((document.querySelector('dialog[open], [role="dialog"]') || {}).textContent || '').slice(0, 200),
      };
    });
    throw new Error('Texte de la bannière absent de l\'aperçu ; images vues : ' + JSON.stringify(seen) + ' (' + e.message.split('\n')[0] + ')');
  });
  // Réglages rapides : la bannière y est reprise (mêmes données que la liste détaillée).
  if ((await page.inputValue('#tpl-quick-banner [data-quick="banner:alt"]')) !== 'Portes ouvertes du Conservatoire — 1er au 15 mars') fail('Bannière absente des réglages rapides');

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
  await page.click('#tpl-preview-search');
  await page.click('#tpl-preview-list [data-value="p:alice.martin@exemple.fr"]');
  await waitPreview([['+', 'Alice Martin']]);

  // ---------- annuler / rétablir : texte, déplacement, suppression ----------
  const identity = page.locator('.block-list[data-depth="0"] > .block-card').first();
  await identity.locator('.block-toggle').click();
  const identityText = identity.locator('textarea');
  await identityText.fill('{{displayName}} — Conservatoire');
  await waitPreview([['+', 'Alice Martin — Conservatoire']]);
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
  // Les actions d'un bloc apparaissent sur le bloc ouvert.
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

  // ---------- réglages rapides : coordonnées, couleurs, logo, bannière (tous annulables) ----------
  // Coordonnées affichées : décocher « Mobile » retire la ligne ; Ctrl+Z la remet.
  if (!(await page.isChecked('#tpl-quick-contact-mobile')) || await page.isChecked('#tpl-quick-contact-street')) fail('Coordonnées affichées : état initial');
  await page.uncheck('#tpl-quick-contact-mobile');
  await page.waitForFunction(() => ![...document.querySelectorAll('.block-card[data-type="field"]')].some((c) => c.textContent.includes('Mobile')));
  await waitPreview([['-', 'Mobile :'], ['+', 'Tél. :']]);
  await page.keyboard.press('Control+z');
  await page.waitForFunction(() => [...document.querySelectorAll('.block-card[data-type="field"]')].some((c) => c.textContent.includes('Mobile')));
  if (!(await page.isChecked('#tpl-quick-contact-mobile'))) fail('Annuler ne recoche pas « Mobile »');
  // Ajouter l'adresse : une ligne « Adresse : » après l'e-mail ; vide pour Alice Martin, elle disparaît d'elle-même
  // (bloc « Masqué »), puis elle est annulée.
  await page.check('#tpl-quick-contact-street');
  const fields = await page.$$eval('.block-list[data-depth="0"] > .block-card[data-type="field"] .block-type', (l) => l.map((e) => e.textContent));
  if (fields.join('|') !== 'Coordonnée : Tél.|Coordonnée : Mobile|Coordonnée : E-mail|Coordonnée : Adresse') fail('Place de l\'adresse : ' + fields.join('|'));
  await page.waitForFunction(() => [...document.querySelectorAll('.block-card[data-type="field"].is-hidden')].some((c) => c.textContent.includes('Adresse')), null, { timeout: 8000 });
  await page.keyboard.press('Control+z');
  await page.waitForFunction(() => ![...document.querySelectorAll('.block-card[data-type="field"]')].some((c) => c.textContent.includes('Adresse')));
  if (await page.isChecked('#tpl-quick-contact-street')) fail('Annuler ne décoche pas « Adresse »');
  // Couleurs prêtes à l'emploi : « Vert » change l'accent et les liens de l'aperçu.
  await page.click('.tpl-palette[data-palette="vert"]');
  if ((await page.getAttribute('.tpl-palette[data-palette="vert"]', 'aria-pressed')) !== 'true') fail('Couleurs « Vert » non marquées');
  await page.waitForFunction(() => {
    const f = document.querySelector('#tpl-preview-box iframe');
    return Boolean(f && f.contentDocument && f.contentDocument.body && /#1E7B4A/i.test(f.contentDocument.body.innerHTML));
  }, null, { timeout: 8000 });
  if ((await page.inputValue('#tpl-quick-color-accentColor')) !== '#1e7b4a') fail('Couleur d\'accent non reprise');
  await page.screenshot({ path: shots + '/ux-modeles-reglages-rapides.png' });
  await page.keyboard.press('Control+z');
  await page.waitForFunction(() => document.querySelector('.tpl-palette[data-palette="bleu"]').getAttribute('aria-pressed') === 'true');
  // Logo : ajouté à gauche du texte (deux colonnes), taille « Moyen » ; sa place se choisit (au-dessus, à droite…), puis
  // tout s'annule.
  const firstType = () => page.evaluate(() => document.querySelector('.block-list[data-depth="0"] > .block-card').dataset.type);
  await page.locator('#tpl-quick-logo input[type="file"]').setInputFiles({ name: 'logo.png', mimeType: 'image/png', buffer: png(400, 100) });
  await page.waitForSelector('#tpl-quick-logo img.tpl-quick-thumb');
  if (!(await page.isChecked('#tpl-logo-gauche')) || (await firstType()) !== 'columns') fail('Logo non placé à gauche du texte');
  if ((await page.inputValue('#tpl-logo-size')) !== 'moyen') fail('Taille du logo par défaut');
  const logoSize = () => page.evaluate(() => {
    const f = document.querySelector('#tpl-preview-box iframe');
    const img = f && f.contentDocument && f.contentDocument.querySelector('img[alt="Logo"]');
    return img ? img.getAttribute('width') + 'x' + img.getAttribute('height') : null;
  });
  await page.waitForFunction(() => { const f = document.querySelector('#tpl-preview-box iframe'); return Boolean(f && f.contentDocument && f.contentDocument.querySelector('img[alt="Logo"]')); }, null, { timeout: 8000 });
  if ((await logoSize()) !== '140x35') fail('Taille du logo : ' + await logoSize());
  await page.click('label[for="tpl-logo-dessus"]');
  await page.waitForFunction(() => document.querySelector('.block-list[data-depth="0"] > .block-card').dataset.type === 'image');
  await page.click('label[for="tpl-logo-droite"]');
  await page.waitForFunction(() => {
    const cols = document.querySelectorAll('.block-list[data-depth="0"] > .block-card[data-type="columns"] .tpl-column');
    return cols.length === 2 && cols[1].querySelector('.block-card[data-type="image"]') !== null;
  });
  await page.selectOption('#tpl-logo-size', 'grand');
  await page.waitForFunction(() => { const f = document.querySelector('#tpl-preview-box iframe'); const img = f && f.contentDocument && f.contentDocument.querySelector('img[alt="Logo"]'); return img && img.getAttribute('width') === '200'; }, null, { timeout: 8000 });
  for (let i = 0; i < 4; i += 1) await page.click('#tpl-undo');
  await page.waitForFunction(() => document.querySelector('.block-list[data-depth="0"] > .block-card').dataset.type === 'text');
  // Bannière : le texte saisi dans les réglages rapides suit dans la liste détaillée et l'aperçu.
  await page.fill('#tpl-quick-banner [data-quick="banner:alt"]', 'Portes ouvertes — 1er au 15 mars');
  await page.waitForFunction(() => document.querySelector('.block-card[data-type="banner"] .block-summary').textContent === 'Portes ouvertes — 1er au 15 mars');
  await page.keyboard.press('Control+z');
  await page.waitForFunction(() => document.querySelector('#tpl-quick-banner [data-quick="banner:alt"]').value === 'Portes ouvertes du Conservatoire — 1er au 15 mars');
  if (!(await previewHtml()).includes('alt="Portes ouvertes du Conservatoire')) {
    await page.waitForFunction(() => {
      const f = document.querySelector('#tpl-preview-box iframe');
      return Boolean(f && f.contentDocument && f.contentDocument.body && /alt="Portes ouvertes du Conservatoire/.test(f.contentDocument.body.innerHTML));
    }, null, { timeout: 8000 });
  }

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
  // Bannière non cliquable : adresse vide acceptée, l'image n'est plus un lien.
  await banner.locator('input[placeholder="https://www.votre-site.fr/evenement"]').fill('');
  await page.waitForFunction(() => {
    const f = document.querySelector('#tpl-preview-box iframe');
    const img = f && f.contentDocument && f.contentDocument.querySelector('img[alt^="Portes ouvertes du Conservatoire"]');
    return Boolean(img && !img.closest('a'));
  }, null, { timeout: 8000 });
  await page.waitForSelector('#tpl-issues .tpl-ok');
  await banner.locator('input[placeholder="https://www.votre-site.fr/evenement"]').fill('https://www.exemple.fr/portes-ouvertes');

  // ---------- enregistrement (Ctrl+S) : la signature est créée, puis « Choisir les destinataires » ----------
  await page.keyboard.press('Control+s');
  await page.waitForFunction(() => /^#\/templates\/t-/.test(location.hash));
  await page.waitForSelector('#tpl-next:has-text("Signature « Portes ouvertes » créée.")');
  if ((await templateCount()) !== 4) fail('Signature non créée à l\'enregistrement');
  if ((await call('GET', '/api/status')).data.lastPublishedVersion !== 0) fail('Enregistrer a envoyé quelque chose aux PC');
  const id = decodeURIComponent((await page.evaluate(() => location.hash)).split('/')[2]);
  const saved = (await call('GET', '/api/templates/' + encodeURIComponent(id))).data;
  if (saved.name !== 'Portes ouvertes' || saved.blocks[0].text !== '{{displayName}} — Conservatoire') fail('Contenu enregistré : ' + JSON.stringify(saved.blocks[0]));
  if (!saved.blocks.some((b) => b.type === 'banner' && /^asset:/.test(b.source) && b.linkUrl === 'https://www.exemple.fr/portes-ouvertes')) fail('Bannière non enregistrée');
  if (saved.style.accentColor && saved.style.accentColor !== '#0B5394') fail('Couleur annulée enregistrée : ' + saved.style.accentColor);
  await waitPreview([['+', 'Conservatoire']]);
  // « Choisir les destinataires » est l'action suivante : le seul bouton bleu (Enregistrer n'est plus bleu).
  if ((await page.locator('#tpl-assign').count()) !== 1 || !(await page.isVisible('#tpl-next #tpl-assign.primary'))) fail('Bouton « Choisir les destinataires » attendu');
  if ((await primaryCount()) !== 1) fail('Un seul bouton bleu après l\'enregistrement : ' + await primaryCount());
  await page.screenshot({ path: shots + '/ux-modeles-enregistre.png' });
  await page.click('#tpl-next #tpl-assign');
  await page.waitForFunction((tid) => location.hash === '#/rules?nouvelle=1&modele=' + tid, id);
  await page.waitForSelector('#back-link .back-chip:has-text("Retour")');

  // ---------- catalogue : nouvelle signature, puis destinataires futurs (campagne) ----------
  await page.goto(base + '#/templates');
  const created = page.locator('.tpl-card[data-template="' + id + '"]');
  await created.waitFor();
  if (!(await created.innerText()).includes('Pas encore utilisée')) fail('Utilisation de la nouvelle signature : ' + await created.innerText());
  if (/Prête à envoyer/.test(await created.innerText())) fail('État affiché alors que rien n\'est à envoyer (personne ne la reçoit)');
  const today = (await call('GET', '/api/templates/' + encodeURIComponent(id) + '/usage')).data.today;
  const day = (offset) => { const d = new Date(today + 'T12:00:00Z'); d.setUTCDate(d.getUTCDate() + offset); return d.toISOString().slice(0, 10); };
  const rules = (await call('GET', '/api/rules')).data.rules;
  rules.unshift({ name: 'Portes ouvertes Ventes', priority: 1, enabled: true, target: { kind: 'Group', value: 'Ventes' }, exclusions: [], action: 'ApplyTemplate', templateId: id, lock: 'Enforced', validFrom: day(10), validUntil: day(24) });
  rules.forEach((r, i) => { r.priority = i + 1; });
  if ((await call('PUT', '/api/rules', rules)).status !== 200) fail('Destinataires refusés');
  await page.reload();
  await created.waitFor();
  const future = await created.innerText();
  if (!/Programmée du .+ inclus pour 2 personnes/.test(future)) fail('Utilisation future : ' + future);
  // Bannière ajoutée sous la signature de chacun (préparée avec ses destinataires) : famille « Bannières », montrée
  // sous un exemple de signature personnelle, ouverte dans l'assistant ; la mise en page détaillée reste accessible.
  const tpl = (await call('GET', '/api/templates/starters')).data.find((s) => s.id === 'complement').template;
  const added = (await call('POST', '/api/ajouts', { rule: { name: 'Noël', enabled: true, target: { kind: 'All' }, exclusions: [], action: 'ApplyTemplate', lock: 'Enforced', draft: true }, template: { ...tpl, name: 'Noël' } })).data;
  await page.reload();
  const noel = page.locator('#tpl-famille-bannieres .tpl-card[data-template="' + added.template.id + '"]');
  await noel.waitFor();
  if (!(await noel.innerText()).includes('Bannière') || !(await noel.innerText()).includes('Destinataires en brouillon')) fail('Carte de la bannière : ' + await noel.innerText());
  if ((await noel.locator('a.tpl-edit').getAttribute('href')) !== '#/banniere/' + added.rule.id) fail('La bannière doit s\'ouvrir dans l\'assistant');
  await noel.scrollIntoViewIfNeeded();
  await page.waitForFunction((tid) => {
    const f = document.querySelector('.tpl-card[data-template="' + tid + '"] iframe');
    return Boolean(f && f.contentDocument && f.contentDocument.body && f.contentDocument.body.textContent.includes('Exemple de signature personnelle'));
  }, added.template.id, { timeout: 8000 });
  await noel.locator('.tpl-menu-button').click();
  if ((await noel.locator('[role="menuitem"]:has-text("Mise en page détaillée")').count()) !== 1) fail('Mise en page détaillée absente du menu de la bannière');
  await page.keyboard.press('Escape');
  await page.screenshot({ path: shots + '/ux-modeles-catalogue-apres.png', fullPage: true });

  // Signature déjà utilisée : l'éditeur le dit en une ligne sous le titre ; « Détails » : ce que deviennent les
  // modifications, destinataires en phrases, « Voir qui la reçoit », « Choisir d'autres destinataires ».
  await page.goto(base + '#/templates/classique');
  await page.waitForSelector('#tpl-impact summary:has-text("Prévue pour 3 personnes")');
  if (await page.isVisible('#tpl-impact .tpl-usage-body')) fail('Détails d\'utilisation dépliés d\'office');
  await page.click('#tpl-impact summary');
  await page.waitForSelector('#tpl-impact .tpl-usage-body:has-text("Vos modifications enregistrées partiront au prochain envoi aux PC : elles concernent 3 personnes")');
  await page.waitForSelector('#tpl-impact li:has-text("Tout le personnel reçoit la signature « Signature classique »")');
  await page.waitForSelector('#tpl-impact a:has-text("Voir qui la reçoit")');
  await page.waitForSelector('#tpl-impact #tpl-impact-assign:has-text("Choisir d\'autres destinataires")');
  // Enregistrer une signature utilisée : « partiront au prochain envoi aux PC » ; rien n'est envoyé.
  await page.click('.tpl-palette[data-palette="bordeaux"]');
  await page.keyboard.press('Control+s');
  await page.waitForSelector('#tpl-next.tpl-next-info:has-text("Elles partiront au prochain envoi aux PC")');
  if ((await call('GET', '/api/status')).data.lastPublishedVersion !== 0) fail('Enregistrer a envoyé quelque chose aux PC');

  // ---------- tablette : onglets « Modifier / Aperçu », bloc sélectionné conservé ----------
  await page.setViewportSize({ width: 820, height: 1180 });
  await page.goto(base + '#/templates/' + encodeURIComponent(id));
  await openFold(page, 'tpl-structure-fold');
  await page.waitForSelector('.block-card[data-type="banner"]');
  if (!(await page.isVisible('#tpl-tab-preview')) || await page.isVisible('#tpl-preview-pane')) fail('Onglets tablette absents');
  await page.locator('.block-card[data-type="banner"] .block-toggle').click();
  await page.fill('#tpl-quick-banner [data-quick="banner:alt"]', 'Portes ouvertes — tablette');
  await noOverflow('éditeur tablette');
  await page.screenshot({ path: shots + '/ux-modeles-tablette-modifier.png' });
  await page.click('#tpl-tab-preview');
  await page.waitForSelector('#tpl-preview-pane', { state: 'visible' });
  if (await page.isVisible('#tpl-edit-pane')) fail('Volet « Modifier » encore visible');
  await page.waitForFunction(() => {
    const f = document.querySelector('#tpl-preview-box iframe');
    return Boolean(f && f.contentDocument && f.contentDocument.body && /alt="Portes ouvertes — tablette"/.test(f.contentDocument.body.innerHTML));
  }, null, { timeout: 8000 });
  await page.screenshot({ path: shots + '/ux-modeles-tablette-apercu.png' });
  await page.click('#tpl-tab-edit');
  await page.waitForSelector('.block-card[data-type="banner"].selected');
  // La saisie est conservée en passant d'un onglet à l'autre.
  if ((await page.inputValue('#tpl-quick-banner [data-quick="banner:alt"]')) !== 'Portes ouvertes — tablette') fail('Saisie perdue en changeant d\'onglet');
  await page.keyboard.press('Control+z');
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
  await page.waitForSelector('#tpl-quick-logo');
  await page.fill('#tpl-preview-search', 'Nom2999');
  await waitPreview([['+', 'Prénom2999 Nom2999']]);
  const editorMs = Date.now() - start;
  // Liste de « Aperçu pour… » sans recherche : 3 profils d'essai et 300 noms au plus (la recherche couvre tout le monde).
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
  console.log('Parcours signatures et bannières : OK — catalogue ' + catalogueMs + ' ms, éditeur ' + editorMs + ' ms avec 3 000 personnes');
})().catch((e) => { console.error(e); process.exit(1); });
