import { state, h, api, toast, issuesList, personName, refreshStatus, navigate } from './core.js';

// ---------- vue : annuaire ----------

function downloadCsvTemplate() {
  const lines = [
    'Adresse e-mail;Prénom;Nom;Fonction;Service;Société;Téléphone;Mobile;Groupes',
    'marie.durand@exemple.fr;Marie;Durand;Comptable;Finance;Exemple SA;+33 1 00 00 00 01;;Finance|Siège',
  ];
  const blob = new Blob(['﻿' + lines.join('\r\n') + '\r\n'], { type: 'text/csv;charset=utf-8' });
  const link = h('a', { href: URL.createObjectURL(blob), download: 'modele-annuaire.csv' });
  document.body.append(link);
  link.click();
  link.remove();
}

export async function renderDirectory(main) {
  const result = h('div');
  const fileInput = h('input', { type: 'file', accept: '.csv,text/csv', 'aria-label': 'Fichier CSV de l\'annuaire' });
  fileInput.addEventListener('change', async () => {
    const file = fileInput.files && fileInput.files[0];
    if (!file) return;
    if (!confirm('L\'import remplace tout l\'annuaire actuel par le contenu du fichier « ' + file.name + ' ». Continuer ?')) { fileInput.value = ''; return; }
    const r = await api('POST', '/api/directory/import', await file.arrayBuffer(), true);
    const data = r.data || {};
    const errors = (data.errors || []).map((e) => ({ severity: 'Warning', location: 'Ligne ' + e.line, message: e.message }));
    if (r.ok) {
      toast(data.imported + ' personne(s) importée(s).');
      await refreshStatus();
      await navigate();
      document.getElementById('view').prepend(h('div', { class: 'card', style: 'margin-bottom:16px' }, h('h3', { text: 'Résultat de l\'import : ' + data.imported + ' personne(s)' }), errors.length ? issuesList(errors) : h('div', { class: 'ok-box', text: 'Toutes les lignes ont été importées.' })));
    } else {
      result.replaceChildren(h('h3', { text: 'Import refusé' }), issuesList(errors.length ? errors : [{ severity: 'Error', message: 'Fichier illisible.' }]));
    }
    fileInput.value = '';
  });

  const tbody = h('tbody', {}, state.directory.map((p) => h('tr', {},
    h('td', {}, h('strong', { text: personName(p) })),
    h('td', { text: p.email }),
    h('td', { text: (p.fields && p.fields.jobTitle) || '—' }),
    h('td', { text: (p.fields && p.fields.department) || '—' }),
    h('td', { text: (p.groups || []).join(', ') || '—' }),
    h('td', { text: p.kind === 'SharedMailbox' ? 'Boîte partagée' : p.kind === 'Service' ? 'Compte technique' : 'Utilisateur' }))));

  main.replaceChildren(
    h('div', { class: 'page-head' },
      h('div', {}, h('h1', { text: 'Annuaire' }), h('p', { class: 'muted', text: 'Les informations des signatures viennent de l\'annuaire. Dans cette version, il se charge depuis un fichier CSV (export Excel accepté).' })),
      h('div', { class: 'row' }, h('button', { type: 'button', onclick: downloadCsvTemplate, text: 'Télécharger un fichier exemple' }))),
    h('div', { class: 'card stack', style: 'margin-bottom:16px' }, h('label', { text: 'Importer un fichier CSV' }), fileInput, result),
    state.directory.length
      ? h('div', { class: 'table-wrap' }, h('table', {}, h('thead', {}, h('tr', {}, ['Nom', 'Adresse', 'Fonction', 'Service', 'Groupes', 'Type'].map((t) => h('th', { text: t })))), tbody))
      : h('p', { class: 'empty', text: 'Annuaire vide.' }));
}
