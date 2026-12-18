using System;
using System.Collections.Generic;
using System.Text;

namespace WurthFrance.Web.PrefectGateway.Models;

/// <summary>
/// Représente la configuration d'un workspace Prefect (multi-tenant).
/// </summary>
public interface IPrefectWorkspace
{
    Guid Id { get; }
    string Name { get; }

    /// <summary>
    /// URL de base de l'API Prefect associée à ce workspace.
    /// Ex: "http://127.0.0.1:8080/api"
    /// </summary>
    string ApiBaseUrl { get; }

    /// <summary>
    /// Clé API Prefect (équivalent PREFECT_API_KEY), envoyée en "Authorization: Bearer {ApiKey}".
    /// Null si le serveur Prefect cible utilise plutôt AuthString (basic auth) ou aucune auth.
    /// </summary>
    string? ApiKey { get; }

    /// <summary>
    /// Chaîne d'authentification basique (équivalent PREFECT_API_AUTH_STRING, format "user:password"),
    /// envoyée en "Authorization: Basic {base64(AuthString)}".
    /// Null si non utilisée.
    /// </summary>
    string? AuthString { get; }
}

public class PrefectWorkspace : IPrefectWorkspace
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required string ApiBaseUrl { get; init; }
    public string? ApiKey { get; init; }
    public string? AuthString { get; init; }
}