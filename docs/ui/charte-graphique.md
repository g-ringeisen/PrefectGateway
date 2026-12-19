# Charte graphique et layout de l'interface PrefectGateway

Décisions validées le 18/12/2026, avant le début de la phase 4 (interface web).

| Sujet | Décision |
|---|---|
| Couleur principale | Neutre (gris anthracite). Le rouge Würth est réservé au logo. |
| Navigation | Menu latéral |
| Mode sombre | Inclus dès la phase 4 (suit le système, bascule manuelle possible) |
| Écran d'accueil | Liste des déploiements (proposition par défaut, à confirmer) |
| Police | Wuerth Sans si les fichiers sont disponibles, sinon police système |

## Principes

1. **La couleur porte une information.** L'interface est grise ; seuls les états des runs et les messages
   (erreur, avertissement, succès) sont colorés. Le rouge signifie toujours « échec » ou « danger »,
   jamais « action principale ».
2. **Densité d'outil de travail.** Tableaux à lignes séparées par un filet plutôt que cartes ; tout
   l'essentiel tient à l'écran sans défilement horizontal à partir de 1280 px.
3. **Ce que l'utilisateur ne peut pas faire n'apparaît pas.** Un bouton « Lancer » ou « Annuler » n'est
   affiché que si le droit correspondant est accordé (la gateway reste l'autorité : le bouton n'est
   qu'un confort).
4. **Un seul bouton principal par écran.** Les autres actions sont secondaires ou discrètes.

## Layout

```
┌──────────────────────────────────────────────────────────────────────┐
│ [logo] PrefectGateway   [Workspace ▾]              [recherche] [GR ▾] │  barre supérieure, 52 px
├──────────────┬───────────────────────────────────────────────────────┤
│ Déploiements │  Titre de page                     [filtres] [action] │
│ Runs         │  ┌─────────────────────────────────────────────────┐  │
│ Artefacts    │  │ tableau / détail                                │  │
│ ──────────── │  │                                                 │  │
│ Clés API     │  └─────────────────────────────────────────────────┘  │
│              │                                                       │
│ [réduire «]  │                                                       │
└──────────────┴───────────────────────────────────────────────────────┘
   220 px (64 px réduit)            contenu, largeur max 1440 px
```

- **Barre supérieure :** logo (version négative en mode sombre) + nom de l'application, sélecteur de
  workspace (masqué s'il n'y en a qu'un), recherche globale, menu utilisateur (identité, groupes,
  thème clair / sombre / système, déconnexion).
- **Menu latéral :** réductible aux icônes ; sous 960 px il devient un tiroir ouvert par un bouton.
- **Fil d'Ariane** sur les pages de détail : `Runs / etl-ventes / quotidien / chocolate-panda`.

### Pages

| Page | Contenu | Actions |
|---|---|---|
| Déploiements | Flux / déploiement, tags, planification, dernier run (état + date) | Lancer (droit `Run`) |
| Détail déploiement | Description, paramètres par défaut, planifications, derniers runs | Lancer |
| Lancement (dialogue) | Formulaire généré à partir du schéma des paramètres, nom et tags optionnels | Lancer / Annuler |
| Runs | Liste filtrable : état, déploiement, période, « lancés par moi » (tag `gw-user:`) | — |
| Détail run | En-tête (état, durée, lancé par, paramètres) ; onglets Logs, Tâches, Artefacts | Annuler le run (droit `Cancel`) |
| Artefacts | Liste par clé, dernière version ; rendu Markdown, tableau, lien | — |
| Clés API | Clés de l'utilisateur, création (affichée une seule fois), révocation | Créer une clé |

## Couleurs

Toutes les couleurs sont des variables CSS ; aucune valeur en dur dans les composants.

### Neutres et interface

| Variable | Clair | Sombre | Usage |
|---|---|---|---|
| `--pg-bg` | `#F5F5F4` | `#141414` | Fond de page |
| `--pg-surface` | `#FFFFFF` | `#1E1E1E` | Barre, menu, tableaux, dialogues |
| `--pg-surface-sunken` | `#EFEFEE` | `#191919` | Menu latéral, zones de logs |
| `--pg-hover` | `#E6E6E4` | `#2A2A2A` | Survol, élément sélectionné |
| `--pg-border` | `#E2E2E0` | `#2E2E2E` | Filets |
| `--pg-text` | `#1A1A1A` | `#EDEDED` | Texte principal |
| `--pg-text-muted` | `#5F5F5C` | `#A3A3A3` | Texte secondaire (contraste ≥ 4,5:1) |
| `--pg-primary` | `#2B2B2B` | `#EDEDED` | Bouton principal (fond) |
| `--pg-on-primary` | `#FFFFFF` | `#141414` | Texte du bouton principal |
| `--pg-focus` | `#1F6FD1` | `#6AA8F0` | Anneau de focus, liens |
| `--pg-brand` | `#CC0000` | `#CC0000` | Logo uniquement |

### États des runs

Toujours **icône + libellé + couleur** (lisible par les daltoniens et en niveaux de gris). Les teintes
suivent la convention de Prefect, pour que les administrateurs s'y retrouvent.

| État Prefect | Libellé | Icône | Fond clair / texte | Fond sombre / texte |
|---|---|---|---|---|
| `SCHEDULED` | Planifié | horloge | `#FAEEDA` / `#633806` | `#3A2A10` / `#FAC775` |
| `PENDING` | En attente | sablier | `#EFEFEF` / `#444444` | `#2C2C2C` / `#D1D1D1` |
| `RUNNING` | En cours | chargement (animé) | `#E6F1FB` / `#0C447C` | `#0F2A45` / `#85B7EB` |
| `COMPLETED` | Terminé | coche | `#EAF3DE` / `#27500A` | `#1E3310` / `#97C459` |
| `FAILED` | Échec | croix | `#FCEBEB` / `#791F1F` | `#3D1717` / `#F09595` |
| `CRASHED` | Planté | éclair | `#FAECE7` / `#712B13` | `#3D1E12` / `#F0997B` |
| `CANCELLING` | Annulation… | interdit | `#EFEFEF` / `#444444` | `#2C2C2C` / `#D1D1D1` |
| `CANCELLED` | Annulé | interdit | `#EFEFEF` / `#444444` | `#2C2C2C` / `#D1D1D1` |
| `PAUSED` | En pause | pause | `#FAEEDA` / `#633806` | `#3A2A10` / `#FAC775` |

Le libellé exact affiché est le **nom** de l'état (ex. « Late », « AwaitingRetry » sont des variantes de
`SCHEDULED`), traduit quand une traduction existe ; la couleur suit le **type**.

### Messages

Erreur : teinte `FAILED`. Avertissement : teinte `SCHEDULED`. Succès : teinte `COMPLETED`.
Information : teinte `RUNNING`.

## Typographie

| Usage | Police | Taille | Graisse |
|---|---|---|---|
| Texte courant, tableaux | Wuerth Sans (repli : police système) | 14 px | 400 (Book) |
| Libellés, en-têtes de colonnes | idem | 13 px | 400, couleur secondaire |
| Titres de page | idem | 20 px | 600 (DemiBold) |
| Titres de section | idem | 16 px | 600 |
| Logs, identifiants, JSON | `ui-monospace, "Cascadia Mono", Consolas, monospace` | 13 px | 400 |

Pile de repli : `"Wuerth Sans", "Segoe UI", system-ui, -apple-system, Roboto, sans-serif`.
Les graisses Black et Black Condensed sont réservées à la communication et ne sont pas utilisées dans
l'interface.

## Logo

- Fichiers : `WRT_Line_RGB.svg` (texte noir, mode clair) et `WRT_Line_RGB_neg.svg` (texte blanc, mode
  sombre). Le SVG est préféré à toutes les autres versions (net à toute taille, 2 Ko).
- Hauteur affichée : 28 px dans la barre supérieure. Le logo n'est ni recoloré, ni déformé, ni placé sur
  un fond coloré.
- Le nom « PrefectGateway » suit le logo, séparé par un filet vertical, en Wuerth Sans 600.

## Icônes

Lucide (https://lucide.dev, licence ISC), le jeu d'icônes de l'interface ui-v2 de Prefect. Les tracés
SVG nécessaires sont recopiés dans `Components/Icon.razor` (aucune dépendance JavaScript) ; pour en
ajouter une, copier le contenu de son `<svg>` depuis lucide.dev. Icônes au trait, 16 px dans les
tableaux et boutons, 18 px dans le menu latéral. La police `Wuerthicons` fournie n'est pas utilisée :
sa table de correspondance n'est pas documentée et elle relève de la même licence restreinte que les
polices.

## Mise en œuvre

L'interface est en Blazor Server (projet `WurthFrance.PrefectGateway.Ui`), sans bibliothèque de
composants : une seule feuille de styles, `wwwroot/app.css`, déclare les variables de la charte et les
classes utilisées par les composants. Les couleurs d'état sont des variables propres
(`--pg-state-{type}-bg` et `--pg-state-{type}-fg`), utilisées par un composant `StateBadge` unique.

## Fichiers de marque et licence

Les polices Wuerth Sans sont **sous licence exclusive du groupe Würth** : elles ne peuvent être ni
cédées ni transférées hors du groupe, et les prestataires externes doivent les supprimer en fin de
projet. Conséquences :

- Les fichiers de marque (polices, et par prudence le logo) **ne sont pas versionnés** dans ce dépôt.
  Ils sont déposés au déploiement dans le dossier `brand/` de la gateway (ignoré par Git), ou dans un
  autre dossier indiqué par `Gateway:Ui:BrandPath`. La gateway les sert sous `/brand/`.
- L'interface fonctionne sans eux : police système et nom de l'application en texte à la place du logo.

Fichiers attendus dans le dossier de marque :

| Fichier | Rôle |
|---|---|
| `WuerthSansVF-Standard.woff2` | Police variable (toutes les graisses, format web) |
| `logo.svg` | `WRT_Line_RGB.svg` |
| `logo-neg.svg` | `WRT_Line_RGB_neg.svg` |

## Textes

- Interface en français ; termes Prefect conservés quand ils sont établis : run, flux (flow),
  déploiement, artefact, tâche (task run), worker.
- Boutons : verbe à l'infinitif, sans point (« Lancer », « Annuler le run », « Créer une clé »).
- Erreurs : ce qui s'est passé, puis quoi faire (« Ce déploiement n'est plus accessible. Actualisez la
  liste. »). Jamais de message technique brut.
- Dates : relatives sous 24 h (« il y a 12 min »), sinon `18/12/2026 03:12` ; heure locale du navigateur,
  date complète au survol.

## Accessibilité

- Contraste ≥ 4,5:1 pour le texte, dans les deux modes.
- Navigation complète au clavier, anneau de focus toujours visible.
- Respect de `prefers-reduced-motion` (pas d'animation de l'icône « En cours »).
