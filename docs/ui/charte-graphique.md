# Charte graphique et layout de l'interface PrefectGateway

Décisions validées le 18/12/2026, avant le début de la phase 4 (interface web).

| Sujet | Décision |
|---|---|
| Couleur principale | Neutre (gris anthracite). Le rouge Würth est réservé au logo. |
| Navigation | Menu latéral |
| Mode sombre | Inclus dès la phase 4 (suit le système, bascule manuelle possible) |
| Écran d'accueil | Tableau de bord |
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
│ Tableau de…  │  Titre de page                              [action]  │
│ Flux         │  [filtres…]                                    [tri]  │
│ Exécutions   │  ┌─────────────────────────────────────────────────┐  │
│              │  │ tableau / détail                                │  │
│ ──────────── │  │                                                 │  │
│ Clés API     │  └─────────────────────────────────────────────────┘  │
│              │                                                       │
│ [réduire «]  │                                                       │
└──────────────┴───────────────────────────────────────────────────────┘
   220 px (64 px réduit)            contenu en pleine largeur (toutes les pages)
```

- **Barre supérieure :** logo (version négative en mode sombre) + nom de l'application, sélecteur de
  workspace (masqué s'il n'y en a qu'un ; en changer garde le menu courant, un détail ramène à sa liste, une page
  hors workspace au tableau de bord), recherche globale, menu utilisateur (identité, groupes,
  thème clair / sombre / système, déconnexion).
- **Menu latéral :** réductible aux icônes ; sous 960 px il devient un tiroir ouvert par un bouton.
- **Fil d'Ariane** sur les pages de détail : `Flux / Chargement des ventes`.
- **Vocabulaire :** pour l'utilisateur final, un « flux » est un déploiement Prefect. On met en avant le nom
  du déploiement ; le nom du flux Prefect qui l'exécute est affiché en petit dessous. Un run Prefect est
  une « exécution » (menu, titres, colonnes et messages ; les URL gardent `runs`).
- **Filtres des listes :** barre sous le titre, filtres à gauche ; « Effacer les filtres » et tri à droite.
  Toute la barre est à la taille du texte courant (champs et boutons Bootstrap de taille normale, sans `-sm`).
  Chaque type de filtre a son composant, le même sur toutes les pages :
  - *texte libre* (nom) : champ `search` avec loupe ;
  - *choix dans une liste* : `MultiSelect`, choix multiple. Largeur fixe : les éléments choisis s'affichent dans le
    champ, puis « +N » pour ceux qui n'y tiennent pas. Une croix dans le champ, ou la première ligne du menu
    (« Tous les… »), vide la sélection. Liste non finie (flux, tags) : `Searchable` ajoute une saisie qui filtre et place
    les éléments déjà choisis en tête. Liste finie et courte (états) : sans saisie ;
  - *période* : `PeriodFilter`, sur le modèle de Prefect : dernière heure, 24 h, 7 j, 30 j, aujourd'hui, durée relative
    libre (passée ou à venir), autour d'un moment, plage de dates ; flèches vers la période voisine de même durée.

### Pages

| Page | Contenu | Actions |
|---|---|---|
| Flux | Tableau pleine largeur, paginé (5 / 10 / 25 / 50 lignes) ; recherche (nom ou tag), filtre par tags (flux portant tous les tags choisis), bouton « Effacer les filtres », tri (A → Z, Z → A, créés, modifiés récemment), critères conservés dans l'URL. Par ligne : nom du déploiement (lien vers le détail), flux Prefect en petit, tags, statut (prêt / non prêt), activité (10 dernières exécutions en barres colorées selon l'état, hauteur selon la durée, comme Prefect ; chaque barre mène à son exécution), dernière exécution (état + date), planification, un picto par artefact de la dernière exécution qui en a produit | Lancer (droit `Run`) |
| Détail d'un flux | Description (markdown), prochaines exécutions, exécutions passées (avec un picto par artefact produit, lien vers toutes les exécutions du flux) ; à droite : planification, informations, artefacts de la dernière exécution qui en a produit (barres de progression, liens, markdown et tableaux ouverts dans une fenêtre) | Lancer, pause / reprise de la planification (droit `Run`) |
| Lancement (dialogue) | Formulaire généré à partir du schéma des paramètres, nom et tags optionnels | Lancer / Annuler |
| Exécutions | Tableau paginé côté Prefect ; recherche (nom), filtres état et flux (choix multiples), tags, période (7 derniers jours par défaut, « Toutes les dates » possible), « Mes exécutions » (auteur dans `created_by`), tri, critères dans l'URL. Par ligne : nom (lien), flux, tags, état, date, durée, lancé par, artefacts | — |
| Détail d'une exécution | Chronologie des tâches, si l'exécution en a (une ligne par tâche : état, nom, barre dans le temps, durée ; dernière tentative par défaut ; au-delà de 10 tâches, regroupées par tâche ; un clic filtre le log) ; log (filtre par niveau, suivi en direct, téléchargement) ; à droite : actions, informations, paramètres, artefacts | Relancer, Réessayer (droit `Run`), Changer l'état (droit `ChangeState`), Annuler l'exécution (droit `Cancel`) |
| Tableau de bord | Filtres tags et période (24 dernières heures par défaut) ; deux tiers à gauche, un tiers à droite (une colonne sous 1200 px). À gauche : histogramme (une barre par exécution, hauteur selon la durée, nombre de barres selon la largeur disponible), pastilles d'état qui comptent et filtrent (en échec, en retard, en attente, en cours, terminées, annulées, planifiées ; choix multiple ; « Planifiées », la prochaine d'abord, est seule à montrer l'avenir : une durée passée y est prolongée d'autant), liste paginée des exécutions correspondantes (sans pastille choisie : en échec et en retard, ou « Tout roule, rien à signaler ! »). À droite : lancement rapide (flux à autocomplétion, pastille verte s'il est prêt, rouge sinon) et « Mes exécutions manuelles » (auteur dans `created_by`, toutes dates, sans les filtres de la page) avec leurs artefacts. Critères dans l'URL | Lancer (droit `Run`) ; un flux sans paramètre part sans dialogue |
| Clés API | Clés de l'utilisateur, création (affichée une seule fois), révocation | Créer une clé |

## Couleurs

Toutes les couleurs sont des variables CSS ; aucune valeur en dur dans les composants. Les variables
Bootstrap (`--bs-*`) sont redéfinies dans `wwwroot/app.css` pour suivre la charte ; les classes Bootstrap
correspondantes s'utilisent directement dans les composants.

### Neutres et interface

| Variable | Clair | Sombre | Usage | Classe Bootstrap |
|---|---|---|---|---|
| `--bs-body-bg` | `#F5F5F4` | `#141414` | Fond de page | `bg-body` |
| `--pg-surface` | `#FFFFFF` | `#1E1E1E` | Barre, cartes, tableaux, menus, dialogues | `card`, `table`, `modal`… |
| `--bs-tertiary-bg` | `#EFEFEE` | `#191919` | Menu latéral, zones de logs | `bg-body-tertiary` |
| `--bs-secondary-bg` | `#E6E6E4` | `#2A2A2A` | Survol, élément sélectionné, tags | `bg-body-secondary` |
| `--bs-border-color` | `#E2E2E0` | `#2E2E2E` | Filets | `border` |
| `--bs-body-color` | `#1A1A1A` | `#EDEDED` | Texte principal | `text-body` |
| `--bs-secondary-color` | `#5F5F5C` | `#A3A3A3` | Texte secondaire (contraste ≥ 4,5:1) | `text-body-secondary` |
| `--pg-primary` | `#2B2B2B` | `#EDEDED` | Bouton principal (fond) | `btn-primary` |
| `--pg-on-primary` | `#FFFFFF` | `#141414` | Texte du bouton principal | `btn-primary` |
| (bleu Bootstrap) | `#0D6EFD` | variante claire | Anneau de focus, liens, cases cochées | — |
| — | `#CC0000` | `#CC0000` | Logo uniquement | — |

Le bleu de Bootstrap est conservé pour le focus, les liens et les cases cochées : il joue le rôle du bleu
de focus de la charte, et le changer demanderait de recompiler Bootstrap (Sass).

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

Les teintes de texte ci-dessus sont trop sombres pour être distinguées : chaque état a aussi une teinte
vive (`--pg-state-{état}-bar`), de contraste ≥ 3:1 sur la surface, en clair comme en sombre. Elle sert :

- aux barres d'activité de la liste des flux et du tableau de bord (barre pleine, 8 px de large, bouts
  ronds de 4 px de rayon ; un run instantané est un disque de 8 px) ;
- aux badges d'état (runs, statut des déploiements, classe `tone-badge`) : icône ou pastille dans la teinte
  vive, fond et bordure teintés (14 % et 45 % de la teinte mêlée à la surface), texte neutre
  (`--bs-body-color`) pour garder un contraste ≥ 4,5:1.

Les couples fond / texte ci-dessus restent ceux des messages (erreur, avertissement, succès, information).

| État | Barre clair | Barre sombre |
|---|---|---|
| `SCHEDULED`, `PAUSED` | `#D97706` | `#FBBF24` |
| `PENDING`, `CANCELLING`, `CANCELLED` | `#78716C` | `#A8A29E` |
| `RUNNING` | `#2563EB` | `#60A5FA` |
| `COMPLETED` | `#16A34A` | `#4ADE80` |
| `FAILED` | `#DC2626` | `#F87171` |
| `CRASHED` | `#EA580C` | `#FB923C` |

### Messages

Erreur : teinte `FAILED`. Avertissement : teinte `SCHEDULED`. Succès : teinte `COMPLETED`.
Information : teinte `RUNNING`.

## Typographie

| Usage | Police | Taille | Graisse |
|---|---|---|---|
| Texte courant, tableaux | Wuerth Sans (repli : police système) | 15,4 px | 400 (Book) |
| Libellés, en-têtes de colonnes | idem | 13,5 px (`small`) | 400, couleur secondaire |
| Titres de page | idem | 23 px (`fs-4`) | 600 (`fw-semibold`) |
| Titres de section, de dialogue | idem | 19 px (`fs-5`) | 600 |
| Logs, identifiants, JSON | `ui-monospace, "Cascadia Mono", Consolas, monospace` (`font-monospace`) | 14,3 px | 400 |

La taille de base est fixée à 15,4 px (`html { font-size: 96.25% }`, 14 px + 10 % après essai le 19/12/2026) : toutes les tailles Bootstrap, en rem,
en découlent.

Pile de repli : `"Wuerth Sans", "Segoe UI", system-ui, -apple-system, Roboto, sans-serif`.
Les graisses Black et Black Condensed sont réservées à la communication et ne sont pas utilisées dans
l'interface.

## Logo

- Fichiers : `WRT_Line_RGB.svg` (texte noir, mode clair) et `WRT_Line_RGB_neg.svg` (texte blanc, mode
  sombre). Le SVG est préféré à toutes les autres versions (net à toute taille, 2 Ko).
- Hauteur visible : 28 px dans la barre supérieure, comme le filet (la marge incluse dans les fichiers est compensée en CSS). Le logo n'est ni recoloré, ni déformé, ni placé sur
  un fond coloré.
- Le nom « PrefectGateway » suit le logo, séparé par un filet vertical, en Wuerth Sans 600. Sous 576 px, le logo est seul.

## Icônes

Lucide (https://lucide.dev, licence ISC), le jeu d'icônes de l'interface ui-v2 de Prefect. Les tracés
SVG nécessaires sont recopiés dans `Components/Icon.razor` (aucune dépendance JavaScript) ; pour en
ajouter une, copier le contenu de son `<svg>` depuis lucide.dev. Icônes au trait, 16 px dans les
tableaux et boutons, 18 px dans le menu latéral. La police `Wuerthicons` fournie n'est pas utilisée :
sa table de correspondance n'est pas documentée et elle relève de la même licence restreinte que les
polices.

## Mise en œuvre

L'interface est en Blazor Server (projet `WurthFrance.PrefectGateway.Ui`) et s'appuie sur
**Bootstrap 5.3, CSS seule** :

- `wwwroot/lib/bootstrap/bootstrap.min.css` : fichier officiel recopié tel quel (version dans son
  en-tête, licence MIT à côté). Pas de npm : mettre à jour Bootstrap, c'est remplacer ce fichier.
- **Pas de JavaScript Bootstrap.** Menus (`Dropdown`), dialogue de lancement (`modal`), tiroir mobile
  (`offcanvas`) et notifications (`toast`) sont des composants Blazor qui posent eux-mêmes la classe
  `show`. Le JavaScript de Bootstrap modifierait la page à l'insu de Blazor.
- Thème clair / sombre : attribut `data-bs-theme` de `<html>`, posé par `wwwroot/app.js`.
- `wwwroot/app.css`, chargé après Bootstrap, ne contient que la charte appliquée aux variables Bootstrap
  et ce que Bootstrap ne fournit pas (coque avec menu latéral réductible, badges d'état des runs,
  fenêtre de reconnexion). Avant d'y ajouter une règle, chercher la classe Bootstrap équivalente.
- Les couleurs d'état sont des variables propres (`--pg-state-{type}-bg` et `--pg-state-{type}-fg`),
  utilisées par un composant `StateBadge` unique.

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

- Interface en français ; termes Prefect conservés quand ils sont établis : flux (flow), déploiement,
  artefact, tâche (task run), worker. Un run est une « exécution » (féminin : « une exécution planifiée »).
- Boutons : verbe à l'infinitif, sans point (« Lancer », « Annuler l'exécution », « Créer une clé »).
- Erreurs : ce qui s'est passé, puis quoi faire (« Ce déploiement n'est plus accessible. Actualisez la
  liste. »). Jamais de message technique brut.
- Dates : relatives sous 24 h (« il y a 12 min »), sinon `18/12/2026 03:12` ; heure locale du navigateur,
  date complète au survol.

## Accessibilité

- Contraste ≥ 4,5:1 pour le texte, dans les deux modes.
- Navigation complète au clavier, anneau de focus toujours visible.
- Respect de `prefers-reduced-motion` (pas d'animation de l'icône « En cours »).

### Pictos d'artefacts

Un picto par artefact, le titre en infobulle (au-delà de 6 dans la liste des flux : « +N », lien vers la page du flux).

| Type | Picto | Clic |
|---|---|---|
| `progress` | jauge | aucun ; le pourcentage est dans l'infobulle |
| `link`, `image` | lien externe / image | ouvre l'adresse (http/https) dans un nouvel onglet |
| `table` | tableau | ouvre le tableau dans une fenêtre |
| `markdown` et autres | document | ouvre le contenu dans une fenêtre |

