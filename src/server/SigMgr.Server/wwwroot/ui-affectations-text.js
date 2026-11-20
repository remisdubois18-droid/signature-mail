// Écrans « Destinataires et périodes » (chantier R2) : petits textes propres à ces écrans. Les phrases, dates, états et
// noms communs viennent de ui-commun.js (ruleSentence, audienceText, periodText…) : rien n'est recopié ici.
import { state, personName } from './core.js';
import { templateName, targetsOf, personByKey, isBanner, plural } from './ui-commun.js';

export const KIND_HINT = { SharedMailbox: 'boîte partagée', Service: 'compte technique' };

// Une règle est-elle une bannière (ou une image retirée) ajoutée sous la signature ?
export const isAddition = (rule) => Boolean(rule) && rule.layer === 'Addition';

// Signatures « de l'organisation » proposées dans le formulaire : les bannières (ajouts) en sont exclues. La liste des
// modèles ne dit pas toujours leur placement : un modèle utilisé par une bannière est aussi reconnu comme bannière.
export function bannerTemplateIds() {
  const ids = new Set(state.rules.filter(isAddition).map((r) => r.templateId).filter(Boolean));
  for (const t of state.templates) if (isBanner(t)) ids.add(t.id);
  return ids;
}

// Nom proposé automatiquement : « Portes ouvertes — Conservatoire », « Signature personnelle — Direction ».
export function autoName(rule) {
  const sig = rule.action === 'NoSignature' ? 'Aucune signature' : rule.action === 'KeepPersonal' ? 'Signature personnelle' : (rule.templateId ? templateName(rule.templateId) : '');
  const targets = targetsOf(rule);
  let who;
  if (!targets.length || targets.some((t) => t.kind === 'All')) who = 'tout le personnel';
  else if (!targets.some((t) => t.value)) who = '';
  else {
    const names = targets.filter((t) => t.value).map((t) => { if (t.kind === 'Group') return t.value; const p = personByKey(t.value); return p ? personName(p) : t.value; });
    who = names.length > 3 ? plural(names.length, 'destinataire', 'destinataires') : names.length > 1 ? names.slice(0, -1).join(', ') + ' et ' + names[names.length - 1] : names[0];
  }
  return [sig, who].filter(Boolean).join(' — ');
}

// Type de travail pour reprendre un brouillon ou modifier : assistant bannière, assistant image, ou formulaire.
export function editHref(rule, kind) {
  if (isAddition(rule)) return (kind === 'image' ? '#/image/' : '#/banniere/') + encodeURIComponent(rule.id);
  return '#/rules?regle=' + encodeURIComponent(rule.id);
}

// Campagne = bannière ou signature avec des dates : elle a une fiche (#/campagne/<id>).
export const isCampaign = (rule) => isAddition(rule) || Boolean(rule.validFrom || rule.validUntil);
