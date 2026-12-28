# Refonte UX

Langue : [English](ux-design.md) | **Français**

**Référence historique (état après #147).** Cette page consigne la proposition de refonte UX et son prototype. Depuis #147, la seule surface de création et de modification de l'application Web est le Studio conversationnel ; les assistants de création, l'éditeur de résultat/versions des BD, les formulaires de la page Livre, les cartes de préparation et les mises à jour SignalR que les versions précédentes de cette page décrivaient comme implémentés ont été retirés, et les parcours que la conversation ne remplace pas restent accessibles sous forme d'[outils ciblés de l'auteur](functional-guide.fr.md#utiliser-les-outils-de-lauteur). Les sections ci-dessous sont mises à jour là où elles décrivent le comportement actuel ; les constats, principes, parcours du prototype et tableaux de correspondance Blazor/Radzen restent le dossier historique de la refonte. Pour le comportement actuel, consultez le [guide fonctionnel](functional-guide.fr.md) et la [surface Web uniquement Studio](architecture.fr.md#surface-web-uniquement-studio).

## Périmètre et aperçu

### Orientation prévue : atelier conversationnel

La [conception approuvée par le propriétaire](assistant-studio.fr.md) et la [simulation autonome](assistant-studio-prototype.fr.html) historique explorent une toile en lecture seule avec un assistant pour BD et livres. Le Studio implémenté est toujours disponible selon les décisions du propriétaire du 28 décembre 2026 ; retouches BD, génération BD confirmée et parité livre sont implémentées. L’[évaluation historique du modèle reste NO-GO](assistant-studio-intent-evaluation.fr.md), ce n’est pas un seuil nouvellement réussi. Depuis #147, le Studio est l’entrée unique pour les BD et les livres : la bibliothèque, **Nouvelle BD** et **Nouveau livre** l’ouvrent, et les anciens liens classiques (y compris les anciens liens de planche `/boards/new?generationId=`, qui résolvent directement le projet du propriétaire) y redirigent. Aucun éditeur classique ni repli ne subsiste ; si la lecture authentifiée des capacités échoue, la page l’indique et ne propose que la bibliothèque et un nouvel essai.

L’implémentation utilise environ 62/38 colonnes sur ordinateur, un panneau inférieur réduit/déplié sur écran étroit, des boutons de contexte natifs, des mentions `@` par nom exact, des réponses rapides, la dictée et la narration/l’export dans le Studio. Les images sauvegardées apparaissent sans attendre les cases en cours ; sélectionner n’applique aucun changement. Une seule région d’état polie hors conversation regroupe les annonces de l’assistant, de la dictée et de la narration ; l’unique journal de conversation ne diffuse pas de texte modèle partiel. Les contrôles ont une hauteur minimale de 44 px, des variables de thème, un focus visible et des règles de mouvement réduit. Les tests de rendu/cycle de vie sont déterministes et ne certifient pas l’usage avec lecteur d’écran ou auteurs réels.

Les livres proposent des boutons de chapitre/contexte accessibles au clavier, la prose sauvegardée comme texte et des badges de personnages liés/photos manquantes. Les cartes de préparation conservent erreurs et contrôles explicites de renvoi/réessai incertain ; le réessai incertain exige avertissement et confirmation distincts, jamais un rechargement. Les cartes Paid distinguent consigne de réécriture complète, remplacement d’illustration de chapitre et approbation du storyboard/sélection de candidat BD. Les images vérifiées sont rechargées même à URL stable ; changer de chapitre/projet écarte les téléchargements tardifs. Des fixtures déterministes de rendu/téléchargement couvrent ces contrôles ; les vérifications locales sans interface couvrent rail/focus et dispositions étroites clair/sombre de l’aperçu Razor sauvegardé, pas Entra, microphone, lecture audio ou fournisseurs réels.

### Palette approuvée

La palette approuvée est appliquée à la maquette et au frontend Blazor en réutilisant les fonds BD clair/sombre existants. La palette claire utilise des boutons principaux bleu pâle, des libellés gris ardoise et des surfaces papier froides. La palette sombre associe boutons principaux bleu électrique, libellés et bordures secondaires violets et surfaces bleu marine. Les fonds des actions principales sont distincts des couleurs de lien et de focus pour préserver un contraste lisible. Les contrôles Radzen partagent les mêmes variables sémantiques de thème.

Ouvrez directement le [prototype HTML interactif anglais](ux-prototype.html) ou sa [version française](ux-prototype.fr.html) dans un navigateur moderne. Les deux propositions intègrent des illustrations SVG originales et des liens relatifs vers les deux images de fond des ressources du projet Web. Conservez l'arborescence du dépôt à l'ouverture ; il n'y a aucune dépendance externe, appel réseau ou authentification. Utilisez `?scoutTheme=light` ou `?scoutTheme=dark` pour choisir le thème initial.

Le prototype couvre la bibliothèque de projets, la création guidée, l'édition de scènes BD, les personnages et références du projet, l'aperçu des planches avec génération simulée et un espace livre illustré distinct. Il ne remplace pas le frontend Blazor de production. Les modifications restent en mémoire et disparaissent au rechargement. Le choix d'une référence ne conserve que son nom de fichier ; il ne lit ni ne téléverse le fichier.

## État de l'implémentation

Le frontend Blazor implémente le cadre adaptatif, la bibliothèque, le Studio, l’aide et le changement de thème, ainsi que l’éditeur de lettrage spatial conservé. La bibliothèque (**Mes histoires**, sur `/` et `/projects`) liste BD et livres avec recherche par titre et filtres par type, ouvre chacun sur `/studio/{projectId}` et conserve la suppression explicitement confirmée ; **+ Une nouvelle BD** et **+ Un livre illustré** démarrent un projet, et l’en-tête du Studio propose **Nouvelle BD** (`/studio`) et **Nouveau livre** (`/studio?type=book`). Les assistants de création, l’éditeur de résultat/versions des BD, les formulaires de la page Livre, la visionneuse plein écran, le formulaire d’ébauche et l’éditeur d’illustration décrits par les versions précédentes de cette page ont été retirés dans #147 parce que le Studio les remplace ; les parcours qu’il ne remplace pas restent accessibles via les [outils de l’auteur ou l’éditeur de lettrage conservé](functional-guide.fr.md#anciens-écrans-et-équivalents-dans-le-studio). Studio prend en charge la lecture/contexte des chapitres, les changements bornés de plan/prose/distribution, la prose et les images de livre confirmées par l’auteur, la narration et l’export EPUB via les services existants. Les routes API, l’historique des planches, les références privées, l’export PNG et les opérations de génération existants sont préservés. Le prototype reste une simulation autonome, pas un client de production.

Les brouillons ne sont pas sauvegardés automatiquement. Des gardes de navigation protègent les modifications non enregistrées, y compris dans l’éditeur de lettrage, dont la sélection et la fermeture de planche sont désactivées tant qu’il contient du travail non enregistré. Les libellés de sauvegarde/génération reflètent la réussite des opérations API. Voir [l'architecture frontend](architecture.fr.md#atelier-frontend) pour les routes et frontières de persistance.

L’ancien espace BD détaillé (trois boutons d’étape, vues **Scenes** et **The board**) a été retiré dans #147. Dans le Studio, le texte de storyboard enregistré, les pastilles de photos manquantes et les images disponibles sont affichés en lecture seule ; sélectionner une case n’ajoute que du contexte à la conversation, et la retouche, la confirmation de génération et le choix de conserver/restaurer restent des clics explicites de l’auteur. Les cases en attente ne masquent pas les images enregistrées.

Sous le canevas de l’assistant, une zone repliable **Outils de l'auteur** propose des outils contextuels : pour les BD **Scénario**, **Brouillon du storyboard**, **Continuité**, **Bible visuelle**, **Planche libre** et **Détails et traces IA** ; pour les livres **Plan du livre** et **Détails et traces IA**. Ce n’est pas un repli universel vers l’ancien éditeur et la conversation reste l’entrée principale. Un outil est monté à sa première ouverture et garde son brouillon masqué, sans le jeter, lorsqu’un autre outil est affiché ; les brouillons non enregistrés déclenchent la protection de navigation du Studio ; tous les outils sont désactivés pendant une opération de l’assistant ; et le Studio relit le projet après un enregistrement. Les outils **Détails et traces IA** sont en lecture seule. Lorsque plus de quatre entrées de bible visuelle s’appliquent à une case, la carte de proposition de génération demande à l’auteur d’en choisir au plus quatre avec **Choisir les entrées visuelles** et **Enregistrer le choix des entrées visuelles** ; **Confirmer et lancer** reste désactivé tant que le choix n’est pas enregistré, et le consentement reste un clic distinct. Aucune revue pilotée par navigateur ni par technologie d’assistance de ces outils n’a été faite ; voir les limites de validation ci-dessous.

Le Studio n’a pas de client SignalR Web : il interroge l’état de sa planche et de ses générations toutes les cinq secondes tant qu’une génération est en file ou en cours. Si une lecture d’état échoue, l’interrogation s’arrête et une erreur indique que les états affichés peuvent être anciens. Le hub de notifications de l’API et les publications Service Bus existent toujours mais n’ont actuellement aucun abonné Web.

La validation comprend la compilation Web, la syntaxe du script de thème, des tests déterministes hors ligne de rendu Razor/HtmlRenderer et des aperçus navigateur statiques synthétiques (voir les [notes de vérification Web](../src/MaiImageGenerator.Web/Verification/README.fr.md)). Ils n’exercent pas les gestionnaires et dialogues Blazor interactifs, l’authentification réelle, les appels réels aux médias ou aux modèles, les lecteurs d’écran, VoiceOver/iOS, le zoom à 200 % ni la revue en contraste élevé ; aucune de ces vérifications n’a été faite, et aucune étude d’utilisabilité ni certification d’accessibilité n’est revendiquée.

## Interaction de préparation des livres

Dans le Studio, **Démarrer et préparer mon livre** (ou une proposition **Confirmer la préparation** confirmée) lance une préparation textuelle unique du plan, des personnages et des scènes de chapitre. La carte **Préparation du livre** affiche l’état persisté sans pourcentage, distinct de la séquence texte/images au premier plan. Les codes d’échec connus ont une explication française, avec un renvoi explicite du message enregistré et un avertissement et une confirmation distincts avant tout réessai incertain ; lire ou recharger ne la relance jamais. Voir [Travailler sur un livre dans le Studio](functional-guide.fr.md#travailler-sur-un-livre-dans-le-studio).

La région de préparation de la page Livre, son volet **Personnages et photos** et l’action **Rédiger et illustrer le livre** décrits par les versions précédentes de cette page ont été retirés dans #147. La prose et les illustrations de chapitre d’un livre sont désormais des propositions Paid que l’auteur confirme dans le Studio ; elles s’exécutent au premier plan via les services de livre existants et remplacent le contenu enregistré, sans sélection de candidat ni restauration de version pour les livres. Les photos de référence se joignent avec le trombone du composeur, et les photos manquantes apparaissent sous forme de pastilles. Les contrôles utilisent les couleurs clair/sombre existantes, le focus clavier et des cibles d’au moins 44 px, avec retour à la ligne à 390 px. Le prototype autonome n’implémente pas ce flux ; les preuves de rendu et de navigateur doivent être présentées séparément.

## Interaction de dictée

Le contrôle Blazor implémenté est réutilisable dans les champs textuels des BD et des livres ; le prototype autonome ne simule pas Speech. Le bouton à bascule comporte un libellé visible, une cible d’au moins 44 px, fonctionne au clavier et expose `aria-pressed` ainsi qu’une information liée sur l’absence de conservation. Les boutons sont voisins des libellés, jamais imbriqués dedans. Repos, enregistrement, transcription, insertion réussie et échec récupérable sont des états distincts. Un indicateur textuel accompagne le minuteur ; la jauge décorative est `aria-hidden` et `prefers-reduced-motion` supprime ses transitions.

La région d’annonce polie signale le début, l’avertissement des 30 secondes restantes, la transcription et le nombre de mots insérés, pas chaque seconde écoulée. Les erreurs françaises spécifiques utilisent `role="alert"` ; les échecs récupérables gardent l’audio en mémoire du navigateur et proposent réessai/abandon pendant au plus dix minutes. Les autres contrôles sont désactivés tant qu’une dictée occupe la page. La saisie et les actions de sauvegarde/génération restent indépendantes, et le focus revient au champ après insertion. Les contrôles passent à la ligne sur petit écran et utilisent les couleurs de thème clair/sombre existantes. Consultez les [champs pris en charge et le clavier](functional-guide.fr.md#dicter-du-texte-dans-les-bd-et-les-livres) ; l’invite réelle d’autorisation du micro et le lecteur d’écran nécessitent encore une vérification humaine.

## Interaction de narration

La barre de narration partagée apparaît sous la planche assemblée, près des contrôles de la case choisie, dans la visionneuse et dans **Le récit** du chapitre de livre. Elle sépare repos/chargement/lecture/pause/erreur, conserve Arrêter pendant le chargement/la lecture et n'affiche que les langues configurées. La lecture d'un livre est désactivée lorsque la prose enregistrée est vide, les modifications non sauvegardées ou le chapitre occupé/en génération, avec une explication. Aucun brouillon n'est enregistré implicitement.

La transcription exacte calculée côté serveur est une liste ordonnée dépliable accessible sans audio, même lorsque la synthèse est désactivée. Le passage courant possède `aria-current="true"` et un repère qui ne dépend pas uniquement de la couleur ; les images de planche/case pointent vers la transcription avec `aria-describedby`. Une seule région polie annonce uniquement la case/le passage courant, pas chaque segment ; les erreurs françaises utilisent `role="alert"`. La mention visible de voix synthétique/préversion reste à côté de la lecture.

Les contrôles utilisent des cibles d'au moins 44 px, un focus visible, un retour à la ligne à 390 px et les couleurs clair/sombre existantes. Ni lecture automatique ni surbrillance animée ; la réduction des mouvements évite le défilement fluide. Fermer la visionneuse rend le focus au bouton d'ouverture et arrête l'audio. Navigation, changement de chapitre, destruction du composant et `pagehide` invalident les passages en attente et libèrent les URL d'objet. Clavier, lecteur d'écran, contraste élevé, zoom 200 %, redistribution à 320 px et Safari/iOS restent des vérifications distinctes des tests déterministes de rendu/JS ; ces derniers ne prouvent pas seuls la conformité WCAG.

## Constats avant la refonte

| Surface existante | Observation | Besoin utilisateur | Traitement proposé |
| --- | --- | --- | --- |
| `MainLayout.razor` | L'entrée principale est « New board » ; la navigation projet est séparée et l'en-tête souligne la connectivité technique. | Comprendre où démarrer et reprendre son travail. | Faire de l'atelier personnel l'entrée ; mettre les histoires et une seule action de création au premier plan. Retirer les diagnostics techniques de l'en-tête principal. |
| `Projects.razor` | Les projets Comic et Book ont des vignettes génériques ; la création expose immédiatement type et métadonnées. | Reconnaître visuellement une histoire et comprendre les formats. | Cartes illustrées, formats explicites, recherche par titre et filtres par type. Décrire le résultat avant les métadonnées. |
| `Home.razor` | Ébauche narrative, métadonnées, disposition, consignes, références et génération partagent une longue colonne. L'aperçu offre déjà une seconde colonne utile. | Obtenir un premier résultat sans formulaire intimidant. | Idée → univers → vérification. Puis éditer une scène sélectionnée à côté de la planche. Conserver l'édition manuelle complète ; replier les paramètres avancés du modèle. |
| Édition de cases BD | Réorganisation et attribution de personnages existent, mais les consignes dominent. | Relier la description à sa position visuelle. | Sélecteurs de scènes numérotés, cellules cliquables, ordre précédent/suivant et personnages explicites. |
| Références de personnages | Les références sont partagées par projet, mais l'UI limite les ajouts à la création initiale. | Établir des personnages reconnaissables sans perdre le contexte. | Onglet de personnages du projet. Les ajouts sur des projets existants nécessitent une implémentation Blazor distincte. |
| Génération et export | Progression par case, erreurs, consignes finales et téléchargement PNG existent. | Savoir ce qui se passe, ce qui a échoué et quoi faire ensuite. | Progression persistante près de l'action principale ; cases réussies visibles après un échec partiel ; régénération complète correctement libellée. Préserver l'inspection technique des consignes en production. |
| `Book.razor` | Chaque chapitre expose résumé, continuité, prose, consigne et actions sur une longue page. | Naviguer dans le plan, se concentrer sur un chapitre et distinguer texte/image. | Navigateur de chapitres et éditeur actif unique. Actions et états d'écriture/illustration distincts. Replier la continuité. |
| Authentification / page introuvable | Authentification déléguée à `RemoteAuthenticatorView` ; aide minimale en cas de page absente. | Se réorienter sans se perdre. | Conserver Entra. Ajouter plus tard un accueil déconnecté cohérent et un retour à l'atelier ; ce ne sont pas des fonctionnalités d'authentification simulées. |

Ce sont des observations du code, pas des résultats d'entretiens, de mesures analytiques ou d'étude d'utilisabilité réelle.

## Principes de conception

- **L'histoire d'abord :** privilégier le langage créatif simple au vocabulaire d'implémentation comme scaffolding.
- **Une prochaine action :** guider la création initiale, puis permettre aux utilisateurs expérimentés d'ajuster chaque scène.
- **Rendre l'artefact tangible :** illustrations éditoriales originales, fonds BD, pages numérotées, accents bleus adaptés au thème et espace généreux. Les accents violets relient l'interface sombre à son décor.
- **Dévoilement progressif :** montrer d'abord les décisions créatives, puis les consignes et contrôles techniques à la demande.
- **Formats distincts, cadre commun :** une BD contient des planches et cases ; un livre contient un plan, des chapitres, de la prose et une illustration par chapitre.
- **La confiance plutôt que la magie :** distinguer simulation, état sauvegardé, génération, échec partiel et export. Ne jamais suggérer la réussite d'une action non implémentée.
- **Accessibilité par défaut :** boutons/dialogues natifs, focus visible, fermeture par Échap, champs libellés, retours dynamiques, états textuels, mouvement réduit et navigation adaptative. Un audit complet reste nécessaire.

## Parcours à essayer dans le prototype

1. Filtrez les cartes, recherchez un titre et réinitialisez une recherche vide.
2. Créez une histoire ; soumettez une idée vide pour voir la validation, choisissez une inspiration, un format et un style, puis vérifiez.
3. Dans une BD, sélectionnez une cellule d'aperçu, modifiez sa description, réorganisez-la et attribuez des personnages.
4. Ajoutez un personnage et choisissez une référence PNG/JPEG locale. Seul le nom du fichier est conservé.
5. Simulez la génération d'une planche. Retournez à la bibliothèque et rouvrez le projet pendant le traitement.
6. Activez le scénario d'incident de la case 2, générez, examinez le résultat partiel puis relancez sans incident.
7. Exportez un exemple terminé. Le SVG téléchargé contient la disposition choisie et un libellé explicite de démonstration. L'export PNG de production reste inchangé.
8. Ouvrez le livre, choisissez un chapitre, modifiez son résumé, générez une prose d'exemple et affichez séparément l'illustration d'exemple.
9. Basculez entre thèmes clair et sombre ; essayez un petit écran/mobile et une navigation au clavier.

## Correspondance d'implémentation Blazor et Radzen

| Responsabilité UI | Composants suggérés | Notes d'intégration |
| --- | --- | --- |
| Cadre partagé | `RadzenLayout`, `RadzenSidebar`, `RadzenPanelMenu`, `RadzenButton` | Remplacer ensemble cadre et navigation ; conserver les frontières d'autorisation et Entra/MSAL. |
| Bibliothèque | `RadzenCard`, `RadzenTextBox`, boutons de filtre, CSS Grid | Conserver les routes par type. Réutiliser les listes propres au propriétaire ; une vraie vignette peut exiger une réponse API supplémentaire revue séparément. |
| Création guidée | `RadzenDialog`, `RadzenSteps`, `RadzenTemplateForm`, validateurs | BD : réutiliser l'ébauche et son brouillon modifiable. Livre : créer le projet puis demander le plan asynchrone. Préserver les brouillons entre étapes et en cas d'échec API. |
| Espace scène | `RadzenTabs`, `RadzenTextArea`, `RadzenDropDown` multiple | Lier aux brouillons et opérations de réorganisation existants. L'aperçu suit la définition d'emplacements sélectionnée, pas un modèle de disposition indépendant. |
| Choix de disposition | `BoardTemplateDefinitions` existant | Standard : 6 cases ; Storyline : 3 ; Dynamic1 et Dynamic2 : 5, avec la case pleine largeur au milieu ou en première ligne. Le prototype respecte ces nombres et placements. |
| Personnages | `RadzenCard`, `RadzenTextBox`, parcours `InputFile` existant | Réutiliser les endpoints authentifiés de personnages/références. Préserver l'isolation propriétaire et les artefacts privés. |
| Progression et erreurs | `RadzenProgressBar`, `RadzenAlert`, `NotificationService` | Réutiliser SignalR et l'état persistant des planches. Préserver les reprises d'actualisation bornées, les échecs de sécurité par case, l'inspection des consignes effectives et le streaming PNG. Ne pas déduire une durée fiable du minuteur du prototype. |
| Espace livre | Navigation des chapitres, `RadzenTextArea`, `RadzenAccordion`, boutons distincts | Préserver interrogation du plan, sauvegarde explicite, avertissements de régénération, erreurs prose/image indépendantes et coordination du contenu restant. Ne pas promettre des chapitres en arrière-plan : ils sont coordonnés par l'API, contrairement aux jobs persistants de plans/planches. |

Réutilisez le paquet Radzen installé ; cette proposition n'ajoute pas de dépendance. Les contrôles HTML natifs de la maquette illustrent les interactions, pas une obligation de remplacer Radzen.

## Limites volontaires du prototype

- Scènes, plans, prose et illustrations sont des exemples locaux fixes ; ils n'interprètent pas l'idée saisie.
- Une seule planche active est simulée par BD. En créer une autre exige une confirmation de remplacement. La production doit conserver toutes les routes et l'historique existants.
- Les exemples de style sont illustratifs, pas des sorties garanties du modèle.
- L'incident BD est synthétique. La reprise régénère toute la planche, pas une seule case ; la reprise par case demanderait un travail backend distinct.
- Le prototype livre omet la régénération du plan, l'ensemble des états d'erreur indépendants et la génération des chapitres restants. Ces capacités existantes ne doivent pas disparaître dans la refonte.
- La mémoire de session n'est pas une sauvegarde automatique. La production doit afficher l'état réel enregistré/non enregistré et protéger les modifications ; elle ne doit pas afficher un badge de sauvegarde avant la réussite de la persistance.
- Aucun tarif, délai garanti de génération, partage public, édition collaborative, export PDF ou autre format de production n'est introduit.

## Ordre de livraison et critères suggérés

1. Introduire cadre, bibliothèque, cartes adaptatives et états vide/chargement/erreur accessibles sans changer les contrats API.
2. Ajouter création guidée et édition contextuelle ; préserver modèles actuels, saisie manuelle, option de reformulation, associations aux projets et téléversement des références.
3. Ajouter le navigateur de chapitres en préservant chaque opération livre et chaque reprise existante.
4. Valider clavier et lecteur d'écran, petits écrans, véritables échecs de génération, reconnexions, échecs de sauvegarde et réouverture des jobs persistants.

Mesurez la réussite auprès d'utilisateurs nouveaux et habituels représentatifs : distinguent-ils BD et livres, atteignent-ils un storyboard modifiable sans aide, retrouvent-ils une histoire et récupèrent-ils après un échec d'image ? Relevez taux de réussite, durée des tâches et points de confusion avant de fixer des objectifs d'amélioration. Aucune amélioration mesurée d'utilisabilité n'est revendiquée par cette maquette.
