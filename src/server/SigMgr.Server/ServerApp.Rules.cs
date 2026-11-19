using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SigMgr.Agent;
using SigMgr.Publishing;
using SigMgr.Rendering;
using SigMgr.Rules;
using SigMgr.Server.DirectoryImport;
using SigMgr.Server.Security;
using SigMgr.Server.Simulation;
using SigMgr.Server.Web;
using SigMgr.Server.Workspace;


namespace SigMgr.Server;

/// <summary>API : Règles, « qui reçoit quoi », signature d'une adresse.</summary>
public static partial class ServerApp
{
    private static void MapRulesApi(RouteGroupBuilder api)
    {
        api.MapGet("/rules", (WorkspaceStore store) =>
        {
            List<SignatureRule> rules = store.GetRules();
            return Results.Ok(new { Rules = rules.OrderBy(r => r.Priority), Issues = RulesEngine.Validate(rules, store.GetTemplates().Keys.ToHashSet(StringComparer.Ordinal)) });
        });

        api.MapPut("/rules", async (List<SignatureRule> rules, WorkspaceStore store) =>
        {
            foreach (SignatureRule rule in rules.Where(r => string.IsNullOrWhiteSpace(r.Id)))
            {
                rule.Id = "r-" + Guid.NewGuid().ToString("N")[..8];
            }

            await store.SaveRulesAsync(rules).ConfigureAwait(false);
            return Results.Ok(new { Rules = rules.OrderBy(r => r.Priority), Issues = RulesEngine.Validate(rules, store.GetTemplates().Keys.ToHashSet(StringComparer.Ordinal)) });
        });

        api.MapGet("/assignments", (string? date, WorkspaceStore store) =>
        {
            if (!TryCompileDraft(store, ParseDate(date), out PublicationResult? result, out IReadOnlyList<PublicationIssue> issues))
            {
                return Results.Ok(new { Ok = false, Issues = issues });
            }

            Dictionary<string, DirectoryRecord> people = store.GetDirectory().ToDictionary(p => p.Id, StringComparer.Ordinal);
            Dictionary<string, SignatureRule> rules = store.GetRules().ToDictionary(r => r.Id, StringComparer.Ordinal);
            Dictionary<string, SignatureTemplate> templates = store.GetTemplates();
            var rows = result!.Assignments.Select(a => new
            {
                a.Address,
                a.PersonId,
                DisplayName = people.TryGetValue(a.PersonId, out DirectoryRecord? p) ? p.DisplayName : a.PersonId,
                a.RuleId,
                RuleName = rules.TryGetValue(a.RuleId, out SignatureRule? r) && r.Name.Length > 0 ? r.Name : a.RuleId,
                a.TemplateId,
                TemplateName = a.TemplateId is not null && templates.TryGetValue(a.TemplateId, out SignatureTemplate? t) ? t.Name : null,
                a.Action,
                a.Lock,
                a.VariantId,
            });
            return Results.Ok(new { Ok = true, Rows = rows, result.Warnings, result.Conflicts, result.SkippedPersons, result.ScheduledChanges });
        });

        api.MapGet("/signature", (string address, string? date, WorkspaceStore store) =>
        {
            if (!TryCompileDraft(store, ParseDate(date), out PublicationResult? result, out IReadOnlyList<PublicationIssue> issues))
            {
                return Results.Ok(new { Ok = false, Issues = issues });
            }

            PublishedVariant? variant = result!.VariantFor(address);
            return variant is null ? Results.Ok(new { Ok = true, Html = (string?)null, Text = (string?)null }) : Results.Ok(new { Ok = true, variant.Html, variant.Text });
        });
    }
}
