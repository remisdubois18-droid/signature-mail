using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SigMgr.Rendering;

namespace SigMgr.Server.Workspace;

/// <summary>Modèles de signature : opérations propres à l'éditeur (renommage).</summary>
public sealed partial class WorkspaceStore
{
    /// <returns>Faux si le modèle n'existe pas.</returns>
    public async Task<bool> RenameTemplateAsync(string id, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Dictionary<string, SignatureTemplate> templates = GetTemplates();
            if (!templates.TryGetValue(id, out SignatureTemplate? template))
            {
                return false;
            }

            template.Name = name;
            Write("templates.json", templates);
            return true;
        }
        finally
        {
            gate.Release();
        }
    }
}
