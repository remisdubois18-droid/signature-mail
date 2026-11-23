using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace SigMgr.Server.Web;

/// <summary>Sert la console web embarquée dans l'exécutable (index.html, app.js, app.css).</summary>
internal static class EmbeddedConsole
{
    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".svg"] = "image/svg+xml",
    };

    public static void MapEmbeddedConsole(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/", () => Serve("index.html"));
        endpoints.MapGet("/assets/{file}", (string file) => Serve(file));

        // « Mes coordonnées » : fenêtre ouverte par le PC de la personne (relayée par son programme), fichiers moi.*.
        endpoints.MapGet("/moi/", () => Serve("moi.html"));
        endpoints.MapGet("/moi/{file}", (string file) => file.StartsWith("moi", StringComparison.Ordinal) ? Serve(file) : Results.NotFound());
    }

    private static IResult Serve(string file)
    {
        if (file.Contains('/', StringComparison.Ordinal) || file.Contains('\\', StringComparison.Ordinal) || file.Contains("..", StringComparison.Ordinal))
        {
            return Results.NotFound();
        }

        Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("console/" + file);
        if (stream is null || !ContentTypes.TryGetValue(Path.GetExtension(file), out string? contentType))
        {
            stream?.Dispose();
            return Results.NotFound();
        }

        return Results.Stream(stream, contentType);
    }
}
