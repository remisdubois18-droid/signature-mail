import { h, api, frDate } from './core.js';

// ---------- vue : publications ----------

export async function renderPublications(main) {
  const res = await api('GET', '/api/publications');
  const items = res.data || [];
  main.replaceChildren(
    h('div', { class: 'page-head' }, h('div', {}, h('h1', { text: 'Publications' }),
      h('p', { class: 'muted', text: 'Chaque publication fige une version signée de toutes les signatures. Les connecteurs et la passerelle n\'appliqueront que des versions publiées. Le « kit passerelle » contient tout ce qu\'il faut pour appliquer une version sur le serveur de la passerelle.' }))),
    items.length
      ? h('div', { class: 'table-wrap' }, h('table', {},
        h('thead', {}, h('tr', {}, ['Version', 'Date', 'Adresses', 'Signatures différentes', 'Sans signature', 'Points d\'attention', 'Changements programmés', 'Passerelle'].map((t) => h('th', { text: t })))),
        h('tbody', {}, items.map((p) => h('tr', {},
          h('td', {}, h('strong', { text: String(p.version) })),
          h('td', { text: new Date(p.publishedAtUtc).toLocaleString('fr-FR') }),
          h('td', { text: String(p.addresses) }),
          h('td', { text: String(p.variants) }),
          h('td', { text: String(p.withoutSignature) }),
          h('td', { text: String((p.warnings || []).length) }),
          h('td', { class: 'small-text', text: (p.scheduledChanges || []).length ? p.scheduledChanges.map(frDate).join(', ') : '—' }),
          h('td', {}, h('a', { class: 'button-link', href: '/api/publications/' + p.version + '/kit', download: 'sigmgr-kit-passerelle-v' + p.version + '.zip', text: 'Télécharger le kit' })))))))
      : h('p', { class: 'empty', text: 'Aucune publication pour l\'instant. Cliquez sur « Publier » en haut à droite.' }));
}
