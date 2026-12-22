# Architecture de PrefectGateway

Ce document explique comment la gateway est construite et les règles à respecter en la modifiant.
Il s'adresse à l'équipe de développement. Les schémas sont en [Mermaid](https://mermaid.js.org/) :
ils s'affichent dans GitHub et dans l'aperçu Markdown de Visual Studio.

## En une phrase

**Une seule garde décide de tout ce qu'un utilisateur peut voir et faire dans Prefect ; le client Python
et l'interface web ne sont que deux portes d'entrée vers cette garde.**

## Vue d'ensemble

```mermaid
flowchart LR
    py["Client Python prefect<br/>(scripts, workers)"]
    web["Navigateur<br/>(interface web)"]

    subgraph gw["PrefectGateway (un seul processus ASP.NET Core)"]
        direction LR
        subgraph e1["Entrée 1 : proxy HTTP"]
            proxy["GatewayProxyHandler<br/>+ YARP"]
        end
        subgraph e2["Entrée 2 : interface Blazor"]
            pages["Pages Razor"] --> api["PrefectApi"] --> guarded["GuardedPrefectClient"]
        end
        guard{{"PrefectRequestGuard<br/>la garde"}}
        audit[("Audit")]
        proxy --> guard
        guarded --> guard
        proxy -.-> audit
        guarded -.-> audit
    end

    prefect[("Serveur Prefect<br/>réservé aux administrateurs")]

    py -- "HTTP + clé API pgw_…<br/>/api/workspaces/{ws}/…" --> proxy
    web -- "SignalR (WebSocket)<br/>cookie de connexion" --> pages
    proxy -- "HTTP + auth string admin" --> prefect
    guarded -- "HTTP + auth string admin" --> prefect
```

Les utilisateurs n'ont jamais accès directement à Prefect : seule la gateway connaît l'auth string
administrateur de chaque workspace. Elle doit donc décider, à chaque requête, ce que l'utilisateur a le
droit de voir ou de faire. C'est le rôle de la **garde**.

## Pourquoi deux entrées ?

Les deux publics ne parlent pas le même langage :

| | Client Python | Interface web |
|---|---|---|
| Qui | scripts, workers, développeurs de flux | équipes d'exploitation |
| Parle | l'API HTTP de Prefect, telle quelle | C#, dans le même processus que la gateway |
| Besoin | un proxy **fidèle** : le client `prefect` ne doit pas voir la différence | des données typées pour afficher des pages |
| Authentification | clé API `pgw_…` | cookie de connexion, ouvert par OIDC ou par le compte Windows (au choix) |

Faire passer l'interface par le proxy HTTP l'obligerait à s'appeler elle-même en HTTP : une
sérialisation, un aller-retour réseau et une gestion de jeton de plus, pour rien. L'interface appelle
donc la garde directement, en mémoire.

## Ce que fait la garde

`PrefectRequestGuard` (projet `Core`, dossier `Guard/`) reçoit une requête Prefect décrite sans HTTP
(utilisateur, workspace, méthode, chemin, corps) et rend une décision : **refusée** (avec le code et le
message à renvoyer) ou **autorisée** (avec la requête à transmettre, éventuellement réécrite).

```mermaid
flowchart TD
    start(["Requête : utilisateur, workspace, méthode, chemin, corps"]) --> ws{"Workspace connu<br/>et accessible ?"}
    ws -- non --> r404w["Refus 404<br/>Workspace not found."]
    ws -- oui --> cat{"Route dans le catalogue ?<br/>(PrefectRoutes)"}
    cat -- non --> r403["Refus 403"]
    cat -- oui --> rule{"Règle de la route"}
    rule -- "liste (filter, count…)" --> filt["Réécrit le filtre :<br/>restreint aux déploiements autorisés"]
    rule -- "objet par id" --> own{"L'objet est-il<br/>dans la portée ?"}
    rule -- "action (lancer, annuler, réessayer, forcer l'état)" --> right{"Droit Run / Cancel / ChangeState<br/>sur le déploiement ?"}
    own -- non --> r404o["Refus 404<br/>… not found."]
    own -- "oui / à vérifier<br/>dans la réponse" --> ok
    right -- non --> r403a["Refus 403<br/>You are not allowed…"]
    right -- oui --> tag["Reconstruit le corps<br/>(auteur dans created_by ou dans le message d'état,<br/>run terminé exigé pour réessayer / forcer)"] --> ok
    filt --> ok(["Autorisée : requête à transmettre<br/>+ vérification éventuelle de la réponse"])
```

Ce qu'il faut retenir :

- **Liste blanche** : une route absente du catalogue est refusée, même si Prefect l'accepte.
- **Portée par déploiement** : les droits portent sur les déploiements ; flux, runs, logs et artefacts
  sont visibles si leur déploiement l'est (voir le README, « Droits et portée »).
- **Un objet hors portée est « introuvable » (404)**, pas « interdit » (403) : on ne révèle pas qu'il existe.
- **Certaines vérifications se font sur la réponse** : pour un run lu par son id, la garde ne connaît son
  déploiement qu'après l'appel. Elle fournit alors une fonction de vérification que l'entrée applique à
  la réponse de Prefect avant de la rendre.

## Les deux parcours, pas à pas

### Entrée 1 : le client Python lit ses déploiements

```mermaid
sequenceDiagram
    autonumber
    participant Py as Client Python
    participant H as GatewayProxyHandler (Host)
    participant G as PrefectRequestGuard (Core)
    participant P as Prefect
    Py->>H: POST /api/workspaces/prod/deployments/filter (clé API)
    H->>H: authentifié ? WebSocket ? en-tête CSRF ?
    H->>G: CheckAsync(utilisateur, "prod", POST, "deployments/filter", corps)
    G-->>H: Autorisée (filtre réécrit)
    H->>P: transfert YARP, auth string admin, corps réécrit
    P-->>H: 200 + liste
    H->>H: vérifie la réponse si demandé, écrit l'audit
    H-->>Py: 200 + liste (seulement les déploiements autorisés)
```

### Entrée 2 : un utilisateur clique sur « Lancer » dans l'interface

```mermaid
sequenceDiagram
    autonumber
    participant B as Navigateur
    participant D as LaunchDialog.razor (Ui)
    participant A as PrefectApi (Ui)
    participant C as GuardedPrefectClient (Infrastructure)
    participant G as PrefectRequestGuard (Core)
    participant P as Prefect
    B->>D: clic « Lancer » (via SignalR)
    D->>A: CreateFlowRunAsync(workspace, déploiement, paramètres)
    A->>C: SendAsync(utilisateur, ws, POST, "deployments/{id}/create_flow_run", corps)
    C->>G: CheckAsync(…) : la même garde que le proxy
    G-->>C: Autorisée (+ headers de l'auteur, voir PrefectCreator)
    C->>P: HTTP, auth string admin
    P-->>C: 201 + run créé
    C->>C: vérifie la réponse si demandé, écrit l'audit
    C-->>A: PrefectResponse(201, corps)
    A-->>D: FlowRun typé
    D-->>B: notification « Exécution lancée »
```

## Partagé ou propre à chaque entrée

C'est le point à surveiller : **la décision est partagée, mais chaque entrée exécute elle-même la
requête autorisée et interprète la réponse.**

| Étape | Proxy (client Python) | Interface web |
|---|---|---|
| Authentification | clé API ou cookie, en HTTP | cookie, lu une fois à l'ouverture de la page |
| Contrôles propres à HTTP (WebSocket, CSRF) | `GatewayProxyHandler` | sans objet : pas de requête HTTP |
| **Décision d'accès** | **`PrefectRequestGuard`** | **`PrefectRequestGuard`** |
| Appel à Prefect | YARP (`PrefectRequestTransformer`) | `HttpClient` « PrefectUser » dans `GuardedPrefectClient` |
| 401 de Prefect → 502 (auth string mal configurée) | `PrefectRequestTransformer` | `GuardedPrefectClient` |
| Vérification de la réponse (`CheckResponse`) | `PrefectRequestTransformer` | `GuardedPrefectClient` |
| Audit | `GatewayProxyHandler` | `GuardedPrefectClient` |
| Données rendues | JSON brut de Prefect | objets C# (`PrefectModels.cs`) |

Les quatre lignes « Appel », « 401 », « Vérification » et « Audit » existent en deux exemplaires, car
YARP ne peut pas servir l'interface. Elles sont courtes, mais une modification faite d'un côté seulement
créerait un écart entre ce que voit le client Python et ce que voit l'interface.

**Le filet de sécurité : `EntryParityTests`** (tests d'intégration). Chaque scénario de droits y est joué
par les deux entrées, contre un vrai Prefect, et doit donner exactement le même résultat : même code,
même message, mêmes objets. Un écart fait échouer le test.

## Règles pour les développeurs

1. **L'interface n'appelle jamais Prefect directement.** Toute donnée Prefect passe par
   `PrefectApi` → `GuardedPrefectClient`. Pas de `HttpClient`, de `IHttpClientFactory` ni de
   `PrefectAdminClient` dans le projet `Ui` : `PrefectAdminClient` voit tout, sans aucun filtre.
   - Le test `UiArchitectureTests` (tests unitaires) échoue si l'un de ces types apparaît dans le projet
     `Ui`. C'est un filet, pas une preuve : la relecture de code reste nécessaire.
   - Exception : `IAccessPolicy` peut être utilisée directement pour savoir à quels workspaces
     l'utilisateur a accès et quels déploiements il peut lancer. Elle ne renvoie que des décisions sur
     ses propres droits, jamais de données Prefect brutes.
2. **Une nouvelle route Prefect se déclare dans le catalogue** (`Core/Routing/PrefectRoutes.cs`), avec sa
   règle d'accès. Elle devient alors utilisable par les deux entrées à la fois.
3. **Un nouveau scénario de droits s'ajoute à `EntryParityTests`**, pas à un test propre à une entrée.
4. **Toucher à l'appel, à la vérification de réponse ou à l'audit d'une entrée = faire la même chose dans
   l'autre** (voir le tableau ci-dessus), puis lancer `EntryParityTests`.
5. **Les modèles de l'interface sont volontairement partiels.** `PrefectModels.cs` ne décrit que les champs
   affichés. L'interface est une vue simplifiée pour l'exploitation des flux : elle n'a pas vocation à
   suivre toutes les évolutions de Prefect. Un champ ajouté par Prefect est ignoré sans erreur.

## Envoi de fichiers (paramètres `x-upload`)

Un paramètre de flux marqué `x-upload` (voir le README) devient un champ fichier dans la fenêtre de lancement.
Le fichier ne passe pas par la connexion temps réel de Blazor, limitée en taille de message : il est envoyé
en HTTP par le navigateur dès qu'il est choisi, avec sa progression.

1. `Components/FileUpload.razor` (via `wwwroot/app.js`) envoie le contenu brut à
   `POST /gateway/uploads/{workspace}/{deploymentId}/{paramètre}` (`Host/Uploads/UploadEndpoints.cs`).
2. Le point d'entrée vérifie que l'utilisateur peut **lancer** ce déploiement (`IAccessPolicy`), puis lit le
   déploiement au nom de l'utilisateur (`GuardedPrefectClient`) pour vérifier que ce paramètre attend bien un
   fichier, et de quel type. Il ne sert donc pas de dépôt libre. Il est audité comme les autres routes.
3. `UploadStorage` (Infrastructure) écrit le fichier sous `StorageRoot` et le garde **en attente**, en mémoire.
4. Au lancement, la fenêtre demande à `UploadStorage` le chemin vu du worker (`FlowRoot`) ou l'URL
   (`BaseUrl`) et l'envoie comme valeur du paramètre. `create_flow_run` passe par la garde comme d'habitude.
5. Fenêtre fermée sans lancer, ou fichier remplacé : le fichier est supprimé. Un fichier en attente depuis
   plus de 24 h (onglet fermé) et les dossiers plus vieux que `RetentionDays` sont supprimés toutes les heures
   (`UploadCleanupService`).

Les fichiers en attente sont suivis en mémoire, comme les circuits Blazor : après un redémarrage, un fichier
envoyé mais pas encore lancé doit être renvoyé.

## Exploitation

Hypothèses retenues : **application interne, 50 utilisateurs simultanés au maximum, une seule instance.**

- **Blazor Server garde un état par onglet ouvert** (un « circuit » SignalR, quelques centaines de Ko en
  mémoire). Pour 50 utilisateurs, c'est négligeable.
- **WebSockets** : l'interface en a besoin. Les activer sur l'hébergement (IIS : fonctionnalité
  « Protocole WebSocket » ; reverse proxy : transmettre les en-têtes `Upgrade` et `Connection`).
- **Redémarrage de la gateway** : les onglets ouverts affichent « Connexion au serveur perdue », puis se
  rechargent seuls quand la gateway répond à nouveau (`Components/ReconnectModal.razor`). Après environ
  6 minutes sans réponse, Blazor abandonne : la fenêtre propose « Réessayer », et un nouvel essai a lieu
  dès que l'utilisateur revient sur l'onglet. Les saisies en cours (dialogue de lancement ouvert) sont perdues.
- **Clés Data Protection** : elles chiffrent les cookies de connexion et les sessions. Si elles sont
  perdues au redémarrage, tout le monde est déconnecté. Définir `Gateway:DataProtection:KeysPath` vers un
  dossier persistant, lisible seulement par le compte de service de la gateway.
- **Plusieurs instances** (non prévu) : il faudrait des sessions persistantes (« sticky sessions ») sur le
  répartiteur de charge et un dossier de clés partagé entre les instances.

## Décisions et alternatives écartées

| Décision | Alternative écartée | Pourquoi |
|---|---|---|
| Interface en Blazor Server | React (pile de l'interface ui-v2 de Prefect) | Équipe de maintenance 100 % .NET : une seule technologie à maîtriser. |
| La garde comme modèle commun | Un modèle typé des données Prefect, partagé par l'API et l'interface | Le client Python attend l'API Prefect telle quelle : le proxy doit rester fidèle. |
| Interface appelant la garde en mémoire | Interface appelant le proxy en HTTP (boucle locale) | Évite un aller-retour HTTP et une gestion de jeton vers soi-même. |
| Envoi de fichier par un point d'entrée HTTP | `InputFile` de Blazor (fichier transmis par SignalR) | Les fichiers peuvent peser des centaines de Mo : écriture en flux, sans limite de message SignalR. |
| YARP conservé pour le proxy | Contrôleurs ASP.NET écrits à la main | YARP transmet fidèlement en-têtes, flux et codes : c'est ce qu'attend le client Python. |
