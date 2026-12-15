// Écran « PC équipés » pour un parc (chantier B, puis refonte R3 : vocabulaire « PC » et « envoi ») : alertes en tête,
// recherche, filtres (dont ceux repris de l'adresse #/agents?filtre=…), tri, fiche d'un PC (verdict face au dernier envoi
// et ce qu'il faut faire), réglages (délai d'alerte, mode strict par groupe), retrait d'un PC, export ; l'encadré
// « Essayer dans votre Outlook » reste en haut.
// Les agents sont simulés par l'API (le vrai agent est testé contre la console en .NET : AgentFleetTests).
// Usage : node tests/e2e/postes.cjs http://127.0.0.1:5092/ <dossier captures>
const { chromium } = require('playwright');
const fs = require('fs');

(async () => {
  const [base, shots = '.'] = process.argv.slice(2);
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1360, height: 900 }, acceptDownloads: true });
  const errors = [];
  page.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  page.on('pageerror', (e) => errors.push(e.message));
  const call = async (method, path, body) => {
    const r = await fetch(new URL(path, base), { method, headers: { 'Content-Type': 'application/json', 'X-SigMgr-Csrf': '1' }, body: body ? JSON.stringify(body) : undefined });
    const text = await r.text();
    return { status: r.status, data: text ? JSON.parse(text) : null };
  };
  const expect = (condition, message) => { if (!condition) throw new Error(message); };

  // Aucun poste : seul l'encadré d'essai est visible, en haut.
  await page.goto(base + '#/agents');
  await page.waitForSelector('text=Essayer dans votre Outlook');
  await page.waitForSelector('text=En attente de l\'agent');
  expect(await page.locator('#fleet').isHidden(), 'Le tableau du parc ne doit pas apparaître sans poste');

  // Un petit parc simulé : publication, puis 5 agents dans des situations différentes.
  expect((await call('POST', '/api/publish')).status === 200, 'Publication impossible');
  const latest = (await call('GET', '/api/agents')).data.latestVersion;
  const id = (c) => c.repeat(32);
  const agents = [
    { agentId: id('1'), machine: 'PC-DIRECTION', user: 'cdubois', accounts: ['chloe.dubois@exemple.fr'], status: 'Installed', sendCheck: { state: 'Active', detail: 'Outlook rejoint' } },
    { agentId: id('2'), machine: 'PC-VENTES-01', user: 'bleroy', accounts: ['bruno.leroy@exemple.fr'], status: 'Installed', applied: 0 },
    { agentId: id('3'), machine: 'PC-ACCUEIL', user: 'accueil', accounts: ['accueil@perso.example'], status: 'Unknown' },
    { agentId: id('4'), machine: 'PC-COMPTA', user: 'compta', accounts: ['emma.petit@exemple.fr'], status: 'Error', detail: 'dossier des signatures inaccessible' },
    { agentId: id('5'), machine: '=CMD-PC', user: 'ancien', accounts: ['alice.martin@exemple.fr'], status: 'Installed', old: true },
  ];
  for (const a of agents) {
    const checkin = { agentId: a.agentId, machine: a.machine, user: a.user, officeVersion: '16.0', accounts: a.accounts, activeVersion: latest };
    if (!a.old) checkin.agentVersion = '0.1.0';
    expect((await call('POST', '/api/agent/checkin', checkin)).status === 200, 'Présentation refusée : ' + a.machine);
    const report = {
      agentId: a.agentId, appliedVersion: a.applied ?? latest, corrections: 0, message: 'à jour',
      accounts: a.accounts.map((account) => ({ account, appliedAddress: account, signatureName: 'Signature Manager', status: a.status, detail: a.detail || '' })),
    };
    if (!a.old) Object.assign(report, { agentVersion: '0.1.0', strictMode: false, sendCheck: a.sendCheck || { state: 'Inactive', detail: 'mode strict non demandé' } });
    expect((await call('POST', '/api/agent/report', report)).status === 200, 'Compte rendu refusé : ' + a.machine);
  }

  // Mode strict imposé au groupe « Direction » ; le poste de direction signale un contrôle à l'envoi impossible.
  await page.goto(base + '#/agents');
  await page.waitForSelector('#fleet-summary');
  await page.click('#fleet-settings > summary');
  await page.fill('#stale-hours', '48');
  expect(await page.inputValue('#account-check') === 'Automatic', 'Comptes des PC : « Automatique » attendu par défaut');
  await page.selectOption('#account-check', 'Declared');
  await page.selectOption('#strict-group-add', 'Direction');
  await page.selectOption('#strict-group-mode', 'on');
  await page.click('#strict-group-button');
  await page.waitForSelector('#fleet-settings td:has-text("Direction")');
  await page.screenshot({ path: shots + '/postes-reglages.png', fullPage: true });
  await page.click('#save-agent-settings');
  await page.waitForSelector('text=Réglages enregistrés');
  let settings = (await call('GET', '/api/agents')).data.settings;
  expect(settings.staleHours === 48 && settings.groups.length === 1 && settings.groups[0].group === 'Direction' && settings.groups[0].strict && settings.accountCheck === 'Declared', 'Réglages non enregistrés : ' + JSON.stringify(settings));
  const strictCheckin = await call('POST', '/api/agent/checkin', { agentId: id('1'), machine: 'PC-DIRECTION', user: 'cdubois', officeVersion: '16.0', accounts: ['chloe.dubois@exemple.fr'], activeVersion: latest, agentVersion: '0.1.0' });
  expect(strictCheckin.data.hideOtherSignatures === true, 'Le poste du groupe Direction doit recevoir le mode strict');
  await call('POST', '/api/agent/report', { agentId: id('1'), appliedVersion: latest, corrections: 0, message: 'à jour', agentVersion: '0.1.0', strictMode: true,
    accounts: [{ account: 'chloe.dubois@exemple.fr', appliedAddress: 'chloe.dubois@exemple.fr', signatureName: 'Signature Manager', status: 'Installed', detail: '' }],
    sendCheck: { state: 'Unavailable', detail: 'Outlook refuse la connexion de l\'agent' } });

  // Alertes en tête (rafraîchies toutes seules), chiffres clés, tableau complet.
  await page.waitForSelector('#fleet-alerts button[data-kind="SendCheck"]', { timeout: 10000 });
  const alertText = await page.locator('#fleet-alerts').innerText();
  expect(/1 PC où le contrôle des messages envoyés est indisponible/.test(alertText), 'Alerte contrôle des messages envoyés absente : ' + alertText);
  expect(/1 PC avec une adresse inconnue des personnes/.test(alertText), 'Alerte adresse inconnue absente : ' + alertText);
  expect(/1 PC en erreur/.test(alertText), 'Alerte erreur absente : ' + alertText);
  expect(!/poste|publication|annuaire/i.test(await page.innerText('#view')), 'Ancien vocabulaire sur l\'écran PC équipés');
  expect(/5 PC équipés · \d sur 5 (a|ont) confirmé le dernier envoi \(n° 1\)/.test(await page.textContent('#fleet-summary')), 'Synthèse : ' + await page.textContent('#fleet-summary'));
  expect(await page.locator('.fleet-table tbody tr').count() === 5, 'Le tableau doit montrer 5 PC');
  // Tri par défaut : alertes graves en premier.
  const firstHealth = await page.locator('.fleet-table tbody tr').first().getAttribute('class');
  expect(firstHealth.includes('health-error'), 'Les postes en alerte doivent venir en premier : ' + firstHealth);
  await page.screenshot({ path: shots + '/postes-parc.png', fullPage: true });

  // L'essai reste en haut de l'écran (replié pour un parc), au-dessus du tableau.
  const trialBox = await page.locator('summary:has-text("Essayer dans votre Outlook")').boundingBox();
  const fleetBox = await page.locator('#fleet').boundingBox();
  expect(trialBox && fleetBox && trialBox.y < fleetBox.y, 'L\'encadré d\'essai doit rester au-dessus du parc');

  // Filtre depuis une alerte, recherche, tri par nom.
  await page.click('#fleet-alerts button[data-kind="UnknownAccount"]');
  await page.waitForFunction(() => document.querySelectorAll('.fleet-table tbody tr').length === 1);
  expect((await page.locator('.fleet-table tbody').innerText()).includes('PC-ACCUEIL'), 'Filtre « compte absent » incorrect');
  await page.selectOption('#fleet-filter', 'all');
  await page.fill('#fleet-search', 'ventes');
  await page.waitForFunction(() => document.querySelectorAll('.fleet-table tbody tr').length === 1);
  expect((await page.locator('#fleet-count').innerText()).startsWith('1 PC'), 'Compteur de recherche incorrect');
  await page.fill('#fleet-search', 'zzz-introuvable');
  await page.waitForSelector('text=Aucun PC ne correspond');
  await page.fill('#fleet-search', '');
  await page.click('button[data-sort="machine"]');
  await page.waitForFunction(() => document.querySelector('th[aria-sort="ascending"] button[data-sort="machine"]'));
  const names = await page.locator('.fleet-table tbody tr .fleet-link').allInnerTexts();
  const sorted = names.slice().sort((a, b) => a.localeCompare(b, 'fr'));
  expect(JSON.stringify(names) === JSON.stringify(sorted), 'Tri par poste incorrect : ' + names.join(', '));
  await page.click('button[data-sort="machine"]');
  await page.waitForFunction(() => document.querySelector('th[aria-sort="descending"] button[data-sort="machine"]'));

  // Export (Excel) : pas de formule exécutable, toutes les colonnes.
  const [download] = await Promise.all([page.waitForEvent('download'), page.click('#fleet-export')]);
  expect(download.suggestedFilename() === 'pc-equipes.csv', 'Nom d\'export inattendu : ' + download.suggestedFilename());
  const csv = fs.readFileSync(await download.path(), 'utf8');
  expect(csv.includes('PC;Utilisateur;Comptes Outlook'), 'En-tête d\'export absent');
  expect(csv.includes('\n\'=CMD-PC;') && !/\n=CMD/.test(csv), 'Cellule commençant par « = » non neutralisée');
  expect(csv.split('\r\n').filter(Boolean).length === 6, 'Export : 5 PC attendus');

  // Filtre repris de l'adresse (liens de l'accueil et des autres écrans) : #/agents?filtre=Error.
  await page.goto(base + '#/agents?filtre=Error');
  await page.waitForFunction(() => document.querySelectorAll('.fleet-table tbody tr').length === 1);
  expect((await page.locator('.fleet-table tbody').innerText()).includes('PC-COMPTA') && await page.inputValue('#fleet-filter') === 'Error', 'Filtre « En erreur » repris de l\'adresse');
  await page.goto(base + '#/agents?filtre=all');
  await page.waitForFunction(() => document.querySelectorAll('.fleet-table tbody tr').length === 5);

  // Fiche d'un PC en retard : verdict face au dernier envoi et ce qu'il faut faire.
  await page.click('a.fleet-link:has-text("PC-VENTES-01")');
  await page.waitForSelector('#agent-verdict');
  const verdict = await page.innerText('#agent-verdict');
  expect(verdict.includes('L\'écart vient du PC, qui n\'a encore reçu aucun envoi') && verdict.includes('Ce qu\'il faut faire'), 'Verdict du PC : ' + verdict);
  await page.goBack();
  await page.waitForSelector('#fleet-summary');

  // Fiche d'un PC : alertes, informations, comptes, historique ; association d'un compte depuis la fiche.
  await page.click('a.fleet-link:has-text("PC-ACCUEIL")');
  await page.waitForSelector('h1:has-text("PC-ACCUEIL")');
  await page.waitForSelector('#agent-alerts');
  await page.waitForSelector('#agent-diagnostic');
  await page.click('#agent-historique > summary'); // historique replié par défaut
  await page.waitForSelector('#agent-history');
  expect((await page.locator('#agent-history').innerText()).includes('1 compte inconnu de Personnes et services'), 'Historique du PC absent');
  await page.selectOption('select[aria-label="Signature à utiliser pour accueil@perso.example"]', 'emma.petit@exemple.fr');
  await page.waitForSelector('text=Association enregistrée');
  expect((await call('GET', '/api/agents')).data.mappings['accueil@perso.example'] === 'emma.petit@exemple.fr', 'Association non enregistrée');
  await page.screenshot({ path: shots + '/postes-fiche.png', fullPage: true });

  // Agent ancien : version et contrôle à l'envoi inconnus, sans erreur d'affichage.
  await page.goto(base + '#/agents/' + id('5'));
  await page.click('#agent-technique > summary'); // détails techniques repliés par défaut
  await page.waitForSelector('text=non transmise (agent ancien)');

  // Retrait d'un PC (confirmation), retour à la liste.
  await page.click('#agent-retirer > summary');
  await page.click('#remove-agent');
  await page.click('dialog[open] button:has-text("Retirer le PC")'); // fenêtre de confirmation commune
  await page.waitForSelector('text=PC retiré de la liste.');
  await page.waitForSelector('#fleet-summary');
  await page.waitForFunction(() => document.querySelectorAll('.fleet-table tbody tr').length === 4);
  expect((await call('GET', '/api/agents')).data.agents.length === 4, 'PC non retiré');
  const before = errors.length;
  await page.goto(base + '#/agents/' + id('5'));
  await page.waitForSelector('text=PC introuvable');
  // Seule erreur attendue : la réponse 404 du PC retiré, que le navigateur signale.
  const extra = errors.splice(before);
  expect(extra.every((e) => e.includes('404')), 'Erreurs inattendues : ' + extra.join(' | '));

  // Tablette (820 px) : le tableau tient dans la largeur, sans défilement horizontal.
  await page.setViewportSize({ width: 820, height: 1180 });
  await page.goto(base + '#/agents');
  await page.waitForSelector('.fleet-table tbody tr');
  const scroll = await page.evaluate(() => Math.max(document.documentElement.scrollWidth - document.documentElement.clientWidth, ...[...document.querySelectorAll('.table-wrap')].map((w) => w.scrollWidth - w.clientWidth)));
  expect(scroll <= 1, 'Défilement horizontal sur tablette : ' + scroll + ' px');
  await page.screenshot({ path: shots + '/postes-tablette.png', fullPage: true });

  // Petit écran : pas de débordement horizontal de la page (le tableau défile dans son cadre).
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(base + '#/agents');
  await page.waitForSelector('#fleet-summary');
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(overflow <= 1, 'Débordement horizontal sur petit écran : ' + overflow + ' px');
  await page.screenshot({ path: shots + '/postes-mobile.png', fullPage: true });

  await browser.close();
  if (errors.length) throw new Error('Erreurs console : ' + errors.join(' | '));
  console.log('Écran PC équipés : OK');
})().catch((e) => { console.error(e); process.exit(1); });
