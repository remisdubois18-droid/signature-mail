// Console Signature Manager — point d'entrée : enregistre les écrans (un fichier par écran) et démarre.
import { api, h, issuesList, navigate, refreshStatus, registerViews, toast } from './core.js';
import { renderResult } from './view-result.js';
import { renderSimulator } from './view-simulator.js';
import { renderTemplates, renderTemplateEditor } from './view-templates.js';
import { renderRules } from './view-rules.js';
import { renderDirectory } from './view-directory.js';
import { renderAgents } from './view-agents.js';
import { renderPublications } from './view-publications.js';
import { renderAdmins } from './view-admins.js';
import { initSession } from './view-login.js';

registerViews({ result: renderResult, simulator: renderSimulator, templates: renderTemplates, rules: renderRules, directory: renderDirectory, publications: renderPublications, agents: renderAgents, admins: renderAdmins });

// ---------- publication ----------

async function publish() {
  const button = document.getElementById('publish-button');
  button.disabled = true;
  try {
    const r = await api('POST', '/api/publish');
    if (r.ok) {
      toast('Version ' + r.data.version + ' publiée : ' + r.data.addresses + ' adresses, ' + r.data.variants + ' signatures.');
      await refreshStatus();
      if (location.hash.startsWith('#/publications')) await navigate(); else location.hash = '#/publications';
    } else {
      const main = document.getElementById('view');
      main.prepend(h('div', { class: 'card stack', style: 'margin-bottom:16px' }, h('h2', { text: 'Publication impossible' }), issuesList(r.data && r.data.issues)));
      toast('Publication impossible : voir les erreurs.', true);
    }
  } finally {
    button.disabled = false;
  }
}

// ---------- démarrage ----------

document.querySelectorAll('.nav-item').forEach((b) => b.addEventListener('click', () => { location.hash = '#/' + b.dataset.view; }));
document.getElementById('publish-button').addEventListener('click', publish);
window.addEventListener('hashchange', navigate);
// Console partagée : connexion d'abord (en mode poste, initSession renvoie vrai tout de suite).
if (await initSession()) {
  refreshStatus();
  navigate();
}
