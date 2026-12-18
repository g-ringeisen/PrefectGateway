# PrefectGateway

Portail entre les utilisateurs finaux et des serveurs Prefect 3 réservés aux administrateurs
(protégés par `PREFECT_SERVER_API_AUTH_STRING`).

La gateway expose une **API compatible Prefect en liste blanche** : chaque route autorisée est
déclarée dans un catalogue, toute autre route est refusée. Elle sert à la fois l'interface web
(à venir) et le client Python `prefect` :

```
PREFECT_API_URL=https://<gateway>/api/workspaces/<workspace>
PREFECT_API_KEY=pgw_...        # clé personnelle émise par la gateway
```

> Ne pas définir `PREFECT_API_AUTH_STRING` côté utilisateur : le client le préfère à la clé.

## Structure

| Projet | Rôle |
|---|---|
| `src/WurthFrance.PrefectGateway.Core` | Modèles, catalogue de routes, format des clés, interfaces (sans dépendance web) |
| `src/WurthFrance.PrefectGateway.Infrastructure` | Implémentations : configuration, audit |
| `src/WurthFrance.PrefectGateway.Host` | ASP.NET Core : authentification, pipeline, transfert YARP |
| `tests/…UnitTests` | Catalogue, clés, règles d'accès, validation de configuration |
| `tests/…IntegrationTests` | Gateway en mémoire contre un vrai serveur Prefect |

## Pipeline d'une requête

`/api/workspaces/{workspace}/{path}` → authentification (clé API ou cookie OIDC) → workspace
accessible ? (sinon 404) → route dans le catalogue ? (sinon 403) → transfert vers Prefect avec
l'auth string du workspace → audit. Les identifiants de l'utilisateur ne sont jamais transmis à
Prefect (liste blanche de headers) et le chemin transmis est celui validé par le catalogue.

Phase 1 : seules les routes techniques sont ouvertes (`health`, `hello`, `admin/version`,
`csrf-token`). Les routes métier arrivent avec le modèle de droits par déploiement.

## Configuration

```jsonc
"Gateway": {
  "Workspaces": {
    "production": {
      "Name": "Production",
      "ApiUrl": "http://prefect-prod:4200/api",
      "AuthString": "<secret : user-secrets / variable d'environnement>",
      "AllowedPrincipals": [ "group:etl-users", "user:alice" ]   // vide = personne
    }
  },
  "ApiKeys": [ /* générées par la commande ci-dessous */ ]
},
"Authentication": {
  "Oidc": { "Authority": "", "ClientId": "", "ClientSecret": "" }  // vide = clés API seulement
}
```

Générer une clé API (la clé s'affiche une seule fois, seule son empreinte est stockée) :

```powershell
dotnet run --project src/WurthFrance.PrefectGateway.Host -- generate-api-key --user alice --id alice-laptop --days 90
```

Endpoints propres à la gateway : `GET /healthz` (anonyme), `GET /gateway/me`,
`GET /gateway/login` et `POST /gateway/logout` (si OIDC est configuré).

## Tests

```powershell
dotnet test PrefectGateway.slnx
```

Les tests qui ont besoin de Prefect utilisent, dans l'ordre :
1. `PREFECTGW_TEST_PREFECT_URL` (+ `PREFECTGW_TEST_PREFECT_AUTH`, défaut `admin:pass`) ;
2. sinon un conteneur `prefecthq/prefect` via Testcontainers ;
3. sinon ils sont ignorés.

Serveur Prefect local pour les tests, sans Docker :

```powershell
$env:PREFECT_SERVER_API_AUTH_STRING = "admin:pass"; prefect server start --host 127.0.0.1 --port 4200
```
