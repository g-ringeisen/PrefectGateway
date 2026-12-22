# PrefectGateway

Portail entre les utilisateurs finaux et des serveurs Prefect 3 réservés aux administrateurs
(protégés par `PREFECT_SERVER_API_AUTH_STRING`).

La gateway expose une **API compatible Prefect en liste blanche** : chaque route autorisée est
déclarée dans un catalogue, toute autre route est refusée. Elle sert le client Python `prefect` :

```
PREFECT_API_URL=https://<gateway>/api/workspaces/<workspace>
PREFECT_API_KEY=pgw_...        # clé personnelle émise par la gateway
```

> Ne pas définir `PREFECT_API_AUTH_STRING` côté utilisateur : le client le préfère à la clé.

Elle offre aussi une **interface web** (Blazor Server, 100 % .NET) pour lancer et suivre les flux.

## Architecture : une garde, deux entrées

```
client Python ──► /api/workspaces/{ws}/…  ──► GatewayProxyHandler (YARP, proxy fidèle) ─┐
                                                                                        ├─► PrefectRequestGuard ─► Prefect
interface web ──► composants Blazor ──► PrefectApi ──► GuardedPrefectClient (en mémoire) ┘     (Core/Guard)
```

Toute décision d'accès (workspace, catalogue des routes, portée, réécriture des filtres,
vérification des réponses) est prise par `PrefectRequestGuard`, dans `Core`. Le proxy et
l'interface n'en sont que deux entrées : l'interface ne voit et ne fait que ce que le client
Python verrait et ferait avec les mêmes droits, et les deux chemins sont audités de la même façon.

Détail, schémas et règles à respecter en développement : [docs/architecture.md](docs/architecture.md).

## Structure

| Projet | Rôle |
|---|---|
| `src/WurthFrance.PrefectGateway.Core` | Modèles, catalogue de routes, **garde** (`Guard/`), format des clés, interfaces (sans dépendance web) |
| `src/WurthFrance.PrefectGateway.Infrastructure` | Implémentations : configuration, audit, appels à Prefect (`GuardedPrefectClient` pour l'interface) |
| `src/WurthFrance.PrefectGateway.Ui` | Interface web Blazor : pages, composants ; styles Bootstrap 5.3 (CSS seule) + `wwwroot/app.css` pour la charte |
| `src/WurthFrance.PrefectGateway.Host` | ASP.NET Core : authentification, proxy YARP, hébergement de l'interface |
| `tests/…UnitTests` | Catalogue, clés, règles d'accès, validation de configuration, formulaire de lancement, formats, règle d'architecture de l'interface (`Architecture/`) |
| `tests/…IntegrationTests` | Gateway en mémoire contre un vrai serveur Prefect, dont la matrice commune aux deux entrées (`EntryParityTests`) |

## Pipeline d'une requête

`/api/workspaces/{workspace}/{path}` → authentification (clé API ou cookie de connexion) → workspace
accessible ? (sinon 404) → route dans le catalogue ? (sinon 403) → application de la portée →
transfert vers Prefect avec l'auth string du workspace → audit. Les identifiants de l'utilisateur
ne sont jamais transmis à Prefect (liste blanche de headers) et le chemin transmis est celui
validé par le catalogue.

## Droits et portée

Les droits portent sur les **déploiements**. Tout le reste en découle :

| Objet | Visible si… |
|---|---|
| Déploiement | il est sélectionné par un droit de l'utilisateur |
| Flux | au moins un de ses déploiements est visible |
| Flow run | son déploiement est visible (les runs sans déploiement ne sont visibles par personne) |
| Task run, log, artefact | son flow run est visible |

Comment la portée est appliquée, selon la route (catalogue : `src/…Core/Routing/PrefectRoutes.cs`) :

- **Listes** (`*/filter`, `*/count`, `*/paginate` des déploiements, flux, flow runs, task runs,
  artefacts) : le corps JSON est réécrit avec `deployments.id.any_` = déploiements autorisés et
  `deployments.operator` forcé à `and_`. Prefect combine toujours ce filtre en ET avec les autres.
- **`logs/filter`** : `logs.flow_run_id.any_` est obligatoire (sinon 422) et restreint aux runs
  autorisés ; `logs.operator` est forcé à `and_`.
- **Lecture d'un objet** : l'identifiant du chemin, ou le contenu de la réponse, est vérifié. Un objet
  hors de portée renvoie le même 404 qu'un objet inexistant.
- Corps JSON ambigu (clé dupliquée, mauvais type, imbrication excessive) : refusé (422).
- Si les droits ne peuvent pas être résolus (Prefect injoignable) : refus (502), jamais d'accès par défaut.

### Actions

Peu d'actions, chacune avec son droit :

| Action | Route | Droit | Contrôles |
|---|---|---|---|
| Lancer un run | `POST deployments/{id}/create_flow_run` | `Run` sur le déploiement | voir ci-dessous |
| Mettre en pause / reprendre la planification | `POST deployments/{id}/pause_deployment`, `resume_deployment` | `Run` sur le déploiement | aucun corps transmis |
| Annuler un run | `POST flow_runs/{id}/set_state` | `Cancel` sur le déploiement du run | état `CANCELLING` uniquement, `force` interdit |
| Réessayer un run terminé (même run, mêmes paramètres) | `POST flow_runs/{id}/set_state` | `Run` sur le déploiement du run | état `SCHEDULED` nommé `AwaitingRetry` uniquement ; run terminé, sinon 409 |
| Forcer l'état d'un run terminé | `POST flow_runs/{id}/set_state` | `ChangeState` sur le déploiement du run | états `COMPLETED`, `FAILED`, `CANCELLED`, `CRASHED` uniquement ; run terminé, sinon 409 |

Objet visible sans le droit d'action : 403 explicite. Objet invisible : le même 404 qu'un objet inexistant.

Les trois actions sur un run partagent la route `set_state` : la gateway classe la demande selon l'état demandé,
puis exige le droit correspondant. Pour le retry et l'état forcé, Prefect a besoin de `force: true` (sinon il
refuse de quitter un état terminal) : la gateway le pose elle-même, après avoir vérifié que le run est terminé
(un run en cours n'est jamais forcé). Elle ajoute aussi l'utilisateur au message d'état
(« … (Retry par alice via PrefectGateway) »), visible dans Prefect. Le run garde son auteur d'origine (`created_by`).
`ChangeState` réécrit l'historique (un échec peut devenir un succès, les automatisations Prefect réagissent) :
ce droit n'est jamais implicite, il s'accorde explicitement et avec parcimonie.

Le corps du lancement passe par une liste blanche ([PrefectActionRewriter.cs](src/WurthFrance.PrefectGateway.Core/Filtering/PrefectActionRewriter.cs)) :

- **Conservés :** `parameters` (validés par Prefect selon le schéma du déploiement), `name`, `tags`, `idempotency_key`,
  état `SCHEDULED` avec `scheduled_time`, `enforce_parameter_schema: true`.
- **Refusés s'ils sont renseignés (422) :** `job_variables` (surcharge de l'infrastructure du worker), `work_queue_name`,
  `parent_task_run_id`, `context`, `empirical_policy`, `infrastructure_document_id`, tout autre état, tout champ inconnu.
- **Ajouté par la gateway :** l'auteur, dans `created_by` (« Created By » dans Prefect). Voir ci-dessous.

#### Auteur d'une exécution

Au lancement, la gateway envoie à Prefect les headers `Prefect-Automation-ID` et `Prefect-Automation-Name`
([PrefectCreator.cs](src/WurthFrance.PrefectGateway.Core/Identity/PrefectCreator.cs)), et Prefect enregistre :

```json
"created_by": { "id": "<UUID v5 de l'utilisateur>", "type": "AUTOMATION", "display_value": "WURTH\\alice" }
```

- L'id est calculé à partir de l'identifiant de l'utilisateur : toujours le même, il sert au filtre « Mes exécutions ».
- `type` vaut `AUTOMATION`, imposé par Prefect. L'interface de la gateway reconnaît un utilisateur à son id ;
  les événements Prefect du run citent en revanche comme créateur une automatisation qui n'existe pas.
- Ces headers sont internes à Prefect et non documentés : s'ils changent, l'auteur disparaît sans erreur. Lancer les
  tests d'intégration avant une montée de version de Prefect.
- Un client ne peut pas les envoyer lui-même : la gateway les remplace.
- Les exécutions antérieures portent l'auteur dans un tag `gw-user:{id}`. Il est encore affiché, mais « Mes exécutions »
  ne les retrouve plus. Ce tag reste interdit aux clients.

Les états transmis à Prefect sont toujours reconstruits par la gateway, jamais relayés tels quels.
`run_deployment()` et `prefect flow-run cancel` fonctionnent avec le client Python standard.
Un run planifié qui n'a pas encore démarré passe directement à `CANCELLED`. Prefect répond alors `REJECT` : c'est son comportement normal.
`run_deployment()` appelé depuis un flow (sous-flux) reste refusé : il relève de l'exécution locale.

`artifacts/{key}/latest` renvoie 404 si la dernière version de la clé appartient à un run hors de portée.

## Configuration

```jsonc
"Gateway": {
  "Workspaces": {
    "production": {
      "Name": "Production",
      "ApiUrl": "http://prefect-prod:4200/api",
      "AuthString": "<secret : user-secrets / variable d'environnement>",
      "Grants": [                                  // aucun droit = workspace invisible
        {
          "Principals": [ "group:etl-finance" ],   // "user:{id}" ou "group:{nom}"
          "Deployments": { "Tags": [ "gw:finance" ] },
          "Actions": [ "View" ]                    // View, Run, Cancel, ChangeState (les trois derniers impliquent View)
        },
        {
          "Principals": [ "user:alice" ],
          "Deployments": { "Names": [ "etl/daily" ], "Ids": [ ] }  // ou "All": true
        }
      ],
      "Uploads": {                                 // facultatif : envoi de fichiers au lancement
        "StorageRoot": "\\\\srv-files\\prefect-uploads\\prod",  // où la gateway écrit
        "FlowRoot": "/mnt/prefect-uploads/prod",   // le même dossier vu du worker (paramètres Path)
        "BaseUrl": "https://fichiers.wurth.local/prod/",  // le même dossier en HTTP (paramètres URL)
        "MaxSizeMb": 500,
        "RetentionDays": 30
      }
    }
  },
  "ApiKeys": [ /* générées par la commande ci-dessous */ ],
  "Access": { "DeploymentCacheSeconds": 60 },      // délai de prise en compte d'un nouveau déploiement
  "DataProtection": { "KeysPath": "D:\\PrefectGateway\\keys" }  // voir « Exploitation »
},
"Authentication": {
  "Oidc": { "Authority": "", "ClientId": "", "ClientSecret": "" },
  "Windows": { "Enabled": false }                  // OIDC ou Windows, pas les deux ; aucun = clés API seulement
}
```

Un déploiement est retenu par un droit s'il correspond à au moins un critère (`All`, `Tags`,
`Names` au format `flux/déploiement`, `Ids`). Les tags sont sensibles à la casse, comme dans Prefect.
La configuration est validée au démarrage.

Générer une clé API (la clé s'affiche une seule fois, seule son empreinte est stockée) :

```powershell
dotnet run --project src/WurthFrance.PrefectGateway.Host -- generate-api-key --user alice --id alice-laptop --days 90
```

Endpoints propres à la gateway : `GET /healthz` (anonyme), `GET /gateway/me`,
`POST /gateway/uploads/{workspace}/{deploymentId}/{paramètre}` (envoi de fichier, voir ci-dessous),
`GET /gateway/login` et `POST /gateway/logout` (si OIDC ou l'authentification Windows est configuré).

### Connexion à l'interface : OIDC ou compte Windows

Un seul des deux modes peut être actif ; la gateway refuse de démarrer si les deux le sont. Dans les deux cas,
`/gateway/login` ouvre une session par cookie (8 h, glissante) et les groupes sont lus à la connexion : un
changement de groupe est pris en compte à la reconnexion. Les clés API fonctionnent toujours en parallèle.

**Compte Windows** (`Authentication:Windows:Enabled` = `true`, serveur Windows uniquement) :

- L'utilisateur est `DOMAINE\compte`, un groupe est `DOMAINE\groupe` (ou son SID). Dans le JSON, doubler la barre :
  `"Principals": [ "group:WURTH\\etl-finance", "user:WURTH\\alice" ]`. Le nom court (`group:etl-finance`) ne correspond pas.
- Pour qu'une personne ait les mêmes droits et le même nom d'auteur avec sa clé API, émettre la clé avec le même
  identifiant : `generate-api-key --user "WURTH\alice"`.
- Seuls les groupes cités dans les droits sont gardés dans la session. Après l'ajout d'un nouveau groupe dans
  `Grants`, ses membres déjà connectés doivent se reconnecter.
- « Se déconnecter » ferme la session de la gateway, pas celle de Windows : « Se connecter » rouvre le même compte.
- **IIS** : activer à la fois l'authentification Windows et l'authentification anonyme sur le site. L'anonyme est
  nécessaire aux clés API et au reste de l'application ; c'est la gateway qui contrôle l'accès.
- **Service Windows (Kestrel)** : pour utiliser Kerberos, enregistrer un SPN `HTTP/<nom de la gateway>` sur le
  compte de service. Sans SPN valide, la connexion repose sur NTLM.
- **Navigateurs** : la connexion est automatique si l'adresse de la gateway est dans la zone Intranet local
  (stratégie de groupe) ; sinon le navigateur demande le compte et le mot de passe.
- **Poste hors domaine** : le compte local est reconnu (`POSTE\compte`), avec ses groupes locaux.

### Paramètres « fichier »

Un paramètre de flux marqué `x-upload` devient, dans la fenêtre de lancement, un champ d'envoi de fichier.
Le fichier est déposé sous `StorageRoot` dans `{aaaa-mm-jj}/{guid}/{nom}`, puis le flux reçoit le même
emplacement vu de son côté : sous `FlowRoot` si le paramètre est un `Path`, sous `BaseUrl` s'il est une URL.

```python
from pathlib import Path
from typing import Annotated
from pydantic import AnyUrl, Field

@flow
def importer(
    fichier: Annotated[Path, Field(json_schema_extra={"x-upload": {"accept": [".csv", ".xlsx"], "maxSizeMb": 50}})],
    annexe: Annotated[AnyUrl | None, Field(json_schema_extra={"x-upload": {}})] = None,
): ...
```

Options de `x-upload` : `accept` (extensions acceptées) et `maxSizeMb` (ne peut pas dépasser `Uploads:MaxSizeMb`).
Un simple `Path` sans marqueur reste un champ texte. Le client Python n'envoie pas de fichier : il peut passer
un chemin directement, le flux doit donc vérifier que le chemin reçu est sous sa racine.

## Exploitation

Dimensionnement retenu : application interne, **50 utilisateurs simultanés au maximum, une seule instance**.
L'interface est en Blazor Server : chaque onglet ouvert garde une connexion (WebSocket) et un petit
état en mémoire sur le serveur, ce qui reste négligeable à cette échelle.

- **WebSockets** à activer sur l'hébergement (IIS : fonctionnalité « Protocole WebSocket » ; reverse
  proxy : transmettre les en-têtes `Upgrade` et `Connection`).
- **`Gateway:DataProtection:KeysPath`** : dossier persistant pour les clés qui chiffrent les cookies de
  connexion et les sessions de l'interface. Sans lui, un redémarrage peut déconnecter tout le monde.
  Restreindre ce dossier au compte de service de la gateway (les clés y sont en clair).
- **Redémarrage** : les onglets ouverts affichent « Connexion au serveur perdue » puis se rechargent seuls.
- **Envoi de fichiers** (`Uploads`) : le compte de service de la gateway doit pouvoir écrire et supprimer
  dans `StorageRoot`, les workers lire sous `FlowRoot` (ou le serveur web servir `BaseUrl`). La taille d'un
  envoi est limitée par `MaxSizeMb` ; derrière IIS, relever aussi `maxAllowedContentLength` (web.config,
  30 Mo par défaut). Les fichiers sont supprimés après `RetentionDays` jours : prévoir une durée qui couvre
  les lancements planifiés et les relances.
- **Plusieurs instances** (non prévu) : sessions persistantes sur le répartiteur de charge et dossier
  de clés partagé.

Plus de détails : [docs/architecture.md](docs/architecture.md#exploitation).

## Lancer en local avec Visual Studio

Visual Studio 2026 (18.x) ouvre `PrefectGateway.slnx` directement.

1. Démarrer le Prefect local, dans un terminal à part (Ctrl+C pour l'arrêter) :
   ```powershell
   .\scripts\start-prefect.ps1
   ```
   Le script lance `prefect server start` depuis le projet `prefect-server` voisin de ce dépôt
   (`..\prefect-server`, ou `-PrefectServerPath <dossier>`), avec son `.venv` et
   `PREFECT_HOME` = ce dossier : adresse, port et base viennent de son `prefect.toml` et de son `.env`.
2. Définir `WurthFrance.PrefectGateway.Host` comme projet de démarrage.
3. Clic droit sur le projet Host → *Gérer les secrets utilisateur* :
   ```json
   {
     "Gateway:Workspaces:local:AuthString": "admin:pass",
     "Gateway:ApiKeys:0:Id": "dev",
     "Gateway:ApiKeys:0:UserId": "<vous>",
     "Gateway:ApiKeys:0:Groups:0": "prefect-users",
     "Gateway:ApiKeys:0:Hash": "<empreinte donnée par generate-api-key>"
   }
   ```
4. F5 avec le profil `http`, puis ouvrir http://localhost:5296 : c'est l'interface web.
   En développement, sans OIDC, elle est ouverte sous l'utilisateur fictif défini dans
   `appsettings.Development.json` (`Authentication:DevelopmentUser`, refusé hors Development).
   Pour vous voir avec vos propres droits, mettez votre identifiant dans les secrets :
   `"Authentication:DevelopmentUser:UserId": "<vous>"`.
   Pour essayer la connexion Windows : `"Authentication:Windows:Enabled": true` dans les secrets (elle
   remplace alors l'utilisateur fictif), avec un droit pour `user:<POSTE>\\<compte>`.
   Attention : les tableaux de configuration (`Grants`) fusionnent **par index** entre
   `appsettings.*.json` et les secrets ; un `Grants:1` dans les secrets remplace celui du fichier.
5. Ouvrir `PrefectGateway.http` dans le projet Host, choisir l'environnement `dev` et mettre
   la clé en clair dans `http-client.env.json.user` (ignoré par git) :
   `{ "dev": { "apiKey": "pgw_..." } }`. Chaque requête indique le résultat attendu.

## Tests

```powershell
dotnet test PrefectGateway.slnx
```

Ou depuis l'Explorateur de tests de Visual Studio, sans configuration :
`tests/local-prefect.runsettings` est appliqué automatiquement au projet d'intégration.

Les tests qui ont besoin de Prefect utilisent, dans l'ordre :
1. le Prefect local défini par `PREFECTGW_TEST_PREFECT_URL` (+ `PREFECTGW_TEST_PREFECT_AUTH`),
   soit `http://127.0.0.1:4200/api` et `admin:pass` via le `.runsettings`, s'il répond ;
2. sinon un conteneur `prefecthq/prefect` via Testcontainers (Docker démarré) ;
3. sinon ils sont ignorés (pas en échec).

Serveur Prefect local pour les tests, sans Docker : `scripts\start-prefect.ps1` (voir plus haut), ou :

```powershell
$env:PREFECT_SERVER_API_AUTH_STRING = "admin:pass"; prefect server start --host 127.0.0.1 --port 4200
```
