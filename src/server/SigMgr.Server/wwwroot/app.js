// Console Signature Manager — point d'entrée : enregistre les écrans (un fichier par écran) et démarre.
import { canLeave, initShell, navigate, publishNow, refreshStatus, registerViews } from './core.js';
import { renderHome } from './view-home.js';
import { renderSettings } from './view-settings.js';
import { renderResult } from './view-result.js';
import { renderSimulator } from './view-simulator.js';
import { renderTemplates, renderTemplateEditor } from './view-templates.js';
import { renderRules } from './view-rules.js';
import { renderCampagne } from './view-campagne.js';
import { renderDirectory } from './view-directory.js';
import { renderAgents } from './view-agents.js';
import { renderPublications } from './view-publications.js';
import { renderAdmins } from './view-admins.js';
import { initSession } from './view-login.js';
import { renderBanniere, renderImage } from './view-banniere.js';

registerViews({ home: renderHome, settings: renderSettings, result: renderResult, simulator: renderSimulator, templates: renderTemplates, rules: renderRules, campagne: renderCampagne, directory: renderDirectory, publications: renderPublications, agents: renderAgents, admins: renderAdmins, banniere: renderBanniere, image: renderImage });

// ---------- démarrage ----------

// Écran quitté avec des modifications non enregistrées (Paramètres…) : on demande avant de changer d'écran.
// L'adresse précédente est lue dans l'événement : un écran peut l'avoir mise à jour (filtres) par history.replaceState.
async function onHashChange(e) {
  const target = location.hash;
  const previous = e && e.oldURL ? new URL(e.oldURL).hash : '';
  if (target === previous) return;
  history.replaceState(null, '', previous || location.pathname);
  if (!(await canLeave())) return;
  history.replaceState(null, '', target);
  await navigate();
}

initShell();
document.getElementById('publish-button').addEventListener('click', () => publishNow());
window.addEventListener('hashchange', onHashChange);
window.addEventListener('beforeunload', (e) => { if (document.body.dataset.unsaved === '1') { e.preventDefault(); e.returnValue = ''; } });
// Console partagée : connexion d'abord (en mode poste, initSession renvoie vrai tout de suite).
if (await initSession()) {
  refreshStatus();
  navigate();
}
