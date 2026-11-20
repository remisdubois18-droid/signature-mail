// Données fictives des parcours UX : la « Ville de Montval » (aucune personne réelle).
// - groupe Conservatoire : 45 fiches (dont 1 désactivée, 1 boîte partagée, 1 directrice aussi dans « Direction ») ;
// - autres services ; option « volumineux » pour un annuaire de plusieurs milliers de personnes ;
// - postes Outlook simulés (présentation + compte rendu, comme le ferait l'agent).
// Utilisable depuis un parcours Playwright : const data = require('./ux-donnees.cjs').

const FIRST = ['Camille', 'Léa', 'Hugo', 'Louis', 'Chloé', 'Inès', 'Jules', 'Manon', 'Nathan', 'Sarah', 'Lucas', 'Emma', 'Tom', 'Zoé', 'Noah', 'Jade', 'Arthur', 'Lina', 'Paul', 'Rose', 'Victor', 'Alice', 'Gabriel', 'Mila', 'Adam'];
const LAST = ['Martin', 'Bernard', 'Dubois', 'Thomas', 'Robert', 'Richard', 'Petit', 'Durand', 'Leroy', 'Moreau', 'Simon', 'Laurent', 'Lefebvre', 'Michel', 'Garcia', 'David', 'Bertrand', 'Roux', 'Vincent', 'Fournier', 'Morel', 'Girard', 'André', 'Mercier', 'Dupont'];
const SERVICES = [['Médiathèque', 'Bibliothécaire'], ['Services techniques', 'Agent technique'], ['État civil', 'Officier d\'état civil'], ['Urbanisme', 'Instructeur'], ['Sports', 'Éducateur sportif']];
const DOMAIN = 'montval.example';

const HEADER = 'Adresse e-mail;Nom affiché;Prénom;Nom;Fonction;Service;Société;Téléphone;Mobile;Bureau;Adresse;Code postal;Ville;Pays;Site web;Groupes;Alias;Type;Actif';

function slug(text) {
  return text.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase().replace(/[^a-z0-9]+/g, '.').replace(/^\.|\.$/g, '');
}

function row(p) {
  return [p.email, p.name, p.first || '', p.last || '', p.title || '', p.service || '', 'Ville de Montval', p.phone || '', p.mobile || '', '', '1 place de la Mairie', '45000', 'Montval', 'France', 'https://www.' + DOMAIN, (p.groups || []).join(' | '), '', p.type || 'Utilisateur', p.active === false ? 'non' : 'oui'].join(';');
}

// Personnes du jeu de données. size : nombre total approximatif (minimum 80).
function people(size = 80) {
  const list = [];
  const used = new Set();
  const person = (first, last, extra) => {
    let email = slug(first) + '.' + slug(last) + '@' + DOMAIN;
    for (let i = 2; used.has(email); i++) email = slug(first) + '.' + slug(last) + i + '@' + DOMAIN;
    used.add(email);
    const p = { email, name: first + ' ' + last, first, last, phone: '+33 2 38 00 ' + String(10 + (list.length % 90)).padStart(2, '0') + ' ' + String(list.length % 100).padStart(2, '0'), ...extra };
    list.push(p);
    return p;
  };
  // Conservatoire : 45 fiches au total dans le groupe.
  person('Camille', 'Rousseau', { title: 'Directrice du conservatoire', service: 'Conservatoire', groups: ['Conservatoire', 'Direction'], mobile: '+33 6 10 20 30 40' });
  person('Bastien', 'Lemoine', { title: 'Professeur de piano', service: 'Conservatoire', groups: ['Conservatoire'], active: false });
  list.push({ email: 'accueil.conservatoire@' + DOMAIN, name: 'Conservatoire — Accueil', service: 'Conservatoire', groups: ['Conservatoire'], type: 'Boîte partagée', phone: '+33 2 38 00 00 50' });
  used.add('accueil.conservatoire@' + DOMAIN);
  for (let i = 0; list.length < 45; i++) {
    person(FIRST[i % FIRST.length], LAST[(i * 7) % LAST.length], {
      title: i % 3 === 0 ? 'Professeure de violon' : i % 3 === 1 ? 'Professeur de solfège' : 'Assistante pédagogique',
      service: 'Conservatoire', groups: ['Conservatoire'], mobile: i % 4 === 0 ? '' : '+33 6 00 00 ' + String(i).padStart(2, '0') + ' 00',
    });
  }
  // Communication et direction.
  person('Élodie', 'Marchand', { title: 'Chargée de communication', service: 'Communication', groups: ['Communication'], mobile: '+33 6 11 22 33 44' });
  person('Maximilien-Alexandre', 'de La Tour d\'Auvergne-Lauraguais', { title: 'Directeur général des services', service: 'Direction', groups: ['Direction'] });
  // Autres services, jusqu'à la taille demandée.
  for (let i = 0; list.length < size; i++) {
    const [service, title] = SERVICES[i % SERVICES.length];
    person(FIRST[(i * 3) % FIRST.length], LAST[(i * 11) % LAST.length], { title, service, groups: [service], mobile: i % 5 === 0 ? '' : '+33 6 ' + String(i % 100).padStart(2, '0') + ' 00 00 00' });
  }
  return list;
}

function csv(size) {
  return '﻿' + [HEADER, ...people(size).map(row)].join('\r\n') + '\r\n';
}

// Remplace l'annuaire de la console par le jeu de données (même chemin que « Importer un fichier » sans aperçu).
async function importDirectory(base, size = 80) {
  const r = await fetch(base + 'api/directory/import', { method: 'POST', headers: { 'X-SigMgr-Csrf': '1', 'Content-Type': 'text/csv' }, body: csv(size) });
  if (!r.ok) throw new Error('import annuaire : ' + r.status + ' ' + await r.text());
  return r.json();
}

// Un poste Outlook simulé : présentation puis compte rendu (version appliquée).
async function simulateAgent(base, { id, machine, user, accounts, appliedVersion }) {
  const post = (path, body) => fetch(base + path, { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-SigMgr-Csrf': '1' }, body: JSON.stringify(body) });
  const checkin = await post('api/agent/checkin', { agentId: id, machine, user, officeVersion: '16.0', accounts, activeVersion: appliedVersion, agentVersion: '0.1.0' });
  if (!checkin.ok) throw new Error('présentation du poste : ' + checkin.status);
  const report = await post('api/agent/report', {
    agentId: id, appliedVersion, corrections: 0, message: 'à jour', agentVersion: '0.1.0', strictMode: false,
    accounts: accounts.map((a) => ({ account: a, appliedAddress: a, signatureName: appliedVersion ? 'Signature Manager' : null, status: appliedVersion ? 'Installed' : 'Unknown', detail: appliedVersion ? 'signature installée' : 'en attente' })),
  });
  if (!report.ok) throw new Error('compte rendu du poste : ' + report.status);
}

module.exports = { DOMAIN, people, csv, importDirectory, simulateAgent, slug };
