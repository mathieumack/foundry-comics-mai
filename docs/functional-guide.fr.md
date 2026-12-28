# Guide fonctionnel

Langue : [English](functional-guide.md) | **Français**

## Objectif et périmètre

MAI Comic Studio est une application pédagogique pour découvrir les services Azure et les modèles MAI en créant des BD et des livres illustrés. Ce n’est pas un outil de publication destiné à la production. Utilisez des histoires synthétiques et non sensibles, et uniquement des images de référence que vous êtes autorisé à traiter. Consultez la [FAQ sur l’IA responsable](responsible-ai.fr.md) avant un atelier.

La plupart des libellés de l’interface sont actuellement en français ; la section dépliable d’exécution du harnais utilise l’anglais. Ce guide décrit les actions implémentées.

## Naviguer dans l’atelier

Après un envoi incertain dans le Studio, **Vérifier ce tour sans nouvel appel** lit uniquement le tour enregistré avec cet identifiant client par un GET authentifié. La vérification restaure les événements sauvegardés et l’état en cours, sans ouvrir de flux, appeler un modèle ni démarrer/appliquer une préparation. Une réservation absente est signalée explicitement ; le message original revient dans la zone de saisie sauf si vous avez déjà saisi un nouveau texte. Seule votre action distincte **Envoyer** soumet une nouvelle demande avec un nouvel identifiant. Répéter la vérification ne crée jamais de tour. Un consentement de préparation sauvegardé sans état de tâche associé est affiché comme incertain : actualisez pour retrouver l’étape réservée exacte, pas pour démarrer automatiquement une autre préparation.

Les aperçus synthétiques de rendu facultatifs (`STUDIO_PREVIEW_DIRECTORY`, par exemple `files\studio-preview`) intègrent leurs CSS, images de fond et contenu mobile en iframe. Ils s’ouvrent indépendamment ; ils ne prouvent ni l’authentification ni la génération réelles.

Le Studio est la seule expérience de création et d’édition des BD comme des livres. Les assistants de création classiques, l’atelier BD classique et l’espace livre classique ont été retirés dans le ticket #147 (dernière phase de l’epic #140) ; il n’existe plus d’éditeur classique de secours. Le Studio est toujours actif une fois authentifié, selon les décisions du propriétaire du 28 décembre 2026, et n’a pas de réglage administrateur de désactivation (consultez le [guide de déploiement](deployment.fr.md#activation-du-studio-et-capacités-produit)). L’[évaluation historique du modèle reste NO-GO](assistant-studio-intent-evaluation.fr.md) ; la disponibilité relevait d’une décision distincte du propriétaire, pas d’une nouvelle évaluation réussie ni d’une autorisation de tests payants ou réels. Le Studio lit les textes enregistrés et prépare les deux formats ; il propose des modifications bornées de BD et de chapitres, et une génération de BD/livre après confirmation auteur. Il ne peut pas examiner les images. Les [capacités sans équivalent dans la conversation](#capacités-sans-équivalent-dans-la-conversation) listent ce que proposaient les écrans retirés et que le Studio n’offre pas.

**Mes histoires** (`/projects`) est la bibliothèque privée des BD et des livres. Chaque carte ouvre `/studio/{projectId}` et la suppression d’un projet y exige une confirmation explicite. La bibliothèque propose **+ Une nouvelle BD** et **+ Un livre illustré**, et l’en-tête du Studio propose **Mes histoires**, **Nouvelle BD** (`/studio`) et **Nouveau livre** (`/studio?type=book`). Les paramètres de requête du Studio sont facultatifs : `type=book` (ou `comic`) présélectionne le type d’histoire ; `inspire=true` place une amorce d’idées dans la boîte à idées une seule fois et n’écrase jamais le texte que vous avez saisi ; `board={boardId}` sélectionne cette planche, et une planche qui n’appartient pas au projet est refusée avec un avis pendant que la planche la plus récente reste affichée. Ces paramètres n’appellent aucune API et ne créent rien à eux seuls.

Si la lecture des capacités du Studio échoue, la page indique que le Studio est indisponible et qu’aucun éditeur de secours n’est proposé. Seuls la bibliothèque (liste et suppression confirmée) et une nouvelle tentative plus tard restent possibles ; un échec transitoire ne ramène jamais les formulaires classiques. Les actions d’auteur conservées dans le Studio sont l’[éditeur de lettrage spatial](#modifier-le-lettrage-dune-planche) (conservé volontairement, décision D4 : la conversation ne le remplace pas), la dictée, la narration, les exports PNG et EPUB, le téléversement de photos de référence, les protections de brouillon et de navigation, la sélection de chapitre/case et l’accessibilité du texte réel.

`/studio` propose une boîte à idées sans formulaire en étapes. Le titre vient de la première phrase (limité à 80 caractères) ; les mentions explicites de manga ou d’aquarelle sélectionnent ce style, sinon la ligne claire est utilisée. La mise en page initiale reste une page de six cases dans cette phase. Ces choix sont annoncés, pas décidés secrètement par le modèle. **Démarrer et préparer** autorise la préparation textuelle de l’idée originale, pas la génération d’images. Si la navigation ou le rechargement précède la réservation d’un tour, l’idée sauvegardée propose un bouton explicite de préparation ; un tour incertain ne peut être vérifié qu’avec le même identifiant client, jamais renvoyé automatiquement comme une nouvelle demande payante.

`/studio/{projectId}` affiche le texte du storyboard, les badges de photos manquantes et les illustrations disponibles sans attendre les cases en cours ; pour un livre, il montre le rail des chapitres, le texte enregistré du chapitre choisi, ses repères de contexte et son illustration téléchargée par l’API authentifiée. Cliquez sur un personnage, une case ou un chapitre pour ajouter du contexte ; tapez `@` suivi du nom exact d’un personnage, ou choisissez-le dans le contrôle de mention. Huit sélections au maximum sont envoyées. Le panneau comprend des réponses rapides et la dictée. Sur écran étroit, il devient un panneau inférieur réduit/déplié utilisable au clavier. La narration s’ouvre sans lecture automatique ; les exports PNG et EPUB réutilisent les téléchargements authentifiés. **Mes histoires** ramène à la bibliothèque.

La conversation survit à la navigation et au rechargement dans le document du projet du propriétaire, pas dans le stockage du navigateur. Les cartes de progression suivent le point de contrôle durable ; une préparation terminée est appliquée uniquement avec le consentement déjà sauvegardé. Utilisez **Actualiser la conversation et la préparation** après une coupure du flux ou un échec d’actualisation. Effacer la conversation demande confirmation et n’annule ni la préparation ni son application. Un envoi échoué ou incertain n’est pas automatiquement répété. Seules des vérifications synthétiques de rendu et de cycle de vie sont réalisées ici : les tests Razor/HtmlRenderer hors ligne déterministes et les aperçus statiques du navigateur n’exercent ni les gestionnaires et dialogues Blazor interactifs, ni l’authentification réelle, ni les appels réels aux médias ou aux modèles, ni les lecteurs d’écran, VoiceOver/iOS, le zoom à 200 % ou la revue en contraste élevé. Ces revues n’ont pas été faites et rien ici ne certifie l’accessibilité. Le smoke test réel idée-vers-BD-préparée n’est ni autorisé ni vérifié.

### Retoucher une BD par la conversation

Sélectionnez une case ou un personnage, puis demandez un remplacement de texte, un dialogue plus court, une scène plus visuelle, une fin renforcée, une description d’apparence, un ajout/renommage/lien/retrait de distribution ou une disposition disponible. Par exemple : « Vue en plongée dans la case 1 », « Raccourcis le dialogue de cette case », « Léa a les cheveux roux, garde sa veste bleue » ou « Ajoute un chat nommé Pixel ». Les remplacements de dialogue par intention sont limités à 200 caractères ; les textes/consignes généraux à 600. Les remplacements de tenue et d’expression conservent chacun la limite existante de 160 caractères et les autres champs d’apparence. Créez d’abord les consignes écrites du personnage si elles manquent. Une demande ambiguë produit une question et des réponses rapides de contexte, jamais une retouche devinée.

Chaque carte affiche cible, champs avant/après, impact et état sauvegardé. Seules les retouches Light pour lesquelles la politique serveur retourne **ApplyWithUndo** sont appliquées immédiatement. Impact positif sur les images, impact inconnu, disposition et retrait de personnage attendent **Appliquer** ; le retrait liste explicitement les liens de distribution/dialogue touchés. **Refuser** rejette une proposition en attente. **Annuler** utilise l’Undo protégé ; des changements dépendants/externes plus récents peuvent refuser l’annulation plutôt qu’écraser le travail. Le volet d’historique conserve les retouches appliquées, annulées, rejetées et périmées. Il est séparé de la conversation : effacer celle-ci ne retire pas le journal et n’annule pas les retouches. Au plus 64 changements/256 Kio sont conservés ; un changement trop volumineux échoue avant application plutôt que perdre son Undo.

Utilisez la pièce jointe de la zone de saisie pour téléverser un PNG/JPEG autorisé, puis sélectionnez un personnage et demandez le rattachement. Seul l’ID du fichier atteint l’assistant, pas ses octets ni une analyse de photo. Vérifiez la cohérence entre référence et description écrite : l’assistant ne détecte pas les contradictions dans les pixels. Annuler un rattachement ou retirer un personnage ne supprime jamais la ressource téléversée.

Les retouches de texte/apparence ne régénèrent et ne sélectionnent **aucune** image. Les badges périmés signalent les illustrations sauvegardées qui ne correspondent plus ; une provenance inconnue n’est pas un impact nul. **Appliquer et régénérer** applique d’abord la retouche, puis ouvre une proposition payante distincte ; cela ne démarre jamais les images seul. « Vérifie la continuité » lit uniquement les faits sauvegardés et signale leur absence/péremption. « Relis le scénario » lit les résultats courants ; sans résultat, le bouton distinct de **revue payante** exige votre clic explicite. Acceptez/ignorez les constats uniquement par leurs boutons ; un constat est un conseil, pas une retouche ni une approbation.

### Confirmer l’illustration et conserver une version

Demandez « Crée la planche » ou « Régénère les cases 1 et 2 », ou utilisez les contrôles d’illustration. L’assistant crée **uniquement une proposition Paid**, avec le nombre exact d’images, les révisions sauvegardées et l’état du budget. Vérifiez le périmètre et cliquez sur sa confirmation : seul ce clic approuve le storyboard et démarre le parcours existant de génération guidée/tentative ciblée. Aucun prix ni délai de livraison n’est promis. Une proposition périmée bloque ; actualisez et demandez-en une nouvelle plutôt qu’illustrer silencieusement des entrées modifiées.

Une nouvelle planche conserve scénario, placements et consignes visuelles applicables courants. Les candidats ciblés conservent distribution, photos et bible visuelle figées de la planche. Si ces éléments ont changé, créez une planche entière ; sa confirmation affiche le nombre total d’images. Réessayez une case échouée avec les entrées figées, ou saisissez un prompt révisé, créez une proposition puis confirmez-la explicitement. Un refus de sécurité exige une reformulation appropriée, pas un réessai identique. Tentatives/appels/échéances existants restent cumulatifs ; un budget inconnu/épuisé ne se réinitialise pas.

Les images arrivent indépendamment ; un échec ne retire pas les réussites. Les nouveaux candidats ciblés ne remplacent pas l’image sélectionnée. Utilisez **Garder cette version** ou **Revenir à la précédente** pour appeler explicitement la sélection ; l’assistant ne choisit pas. Cartes de conversation/tâches et historique distinct de génération restaurent les états en attente, en cours, partiellement échoué, terminé, annulé et incertain après rechargement. Une demande multicase traite une case à la fois ; après rechargement, continuez explicitement ses cases restantes déjà autorisées. Répéter la confirmation vérifie uniquement les mêmes IDs sauvegardés. Un envoi réservé mais non confirmé n’est jamais renvoyé : actualisez son état connu plutôt que créer un doublon. Effacer la conversation n’annule pas les tâches et ne retire pas leur historique de reprise.

### Travailler sur un livre dans le Studio

Ouvrez un livre sauvegardé dans `/studio/{projectId}` ou choisissez **Livre** dans la boîte à idées. L’action de première idée prépare le plan via le service durable existant ; seul le clic initial sur l’idée originale autorise cette préparation précise. La reprise après rechargement lit son association de requête enregistrée et n’enfile jamais un remplacement. Le rail choisit un chapitre sauvegardé ; sa vue de lecture présente résumé, prose, repères des personnages liés avec l’état des photos manquantes et illustration téléchargée par l’API authentifiée. **Écouter le chapitre** et l’export EPUB réutilisent les parcours existants.

Demandez le remplacement d’un passage, le remplacement complet d’un champ du plan (titre, résumé, événements des personnages ou continuité), ou la distribution du chapitre. Le serveur affiche avant/après et la révision BookPlan attendue ; les changements jusqu’à 160 caractères sont Light et s’appliquent avec Annuler protégé, tandis qu’un passage de prose dont l’ancien ou le nouveau texte dépasse 160 caractères est Large et attend le clic de l’auteur. La limite est inclusive : 160 est Light, 161 est Large. Une réécriture complète de prose de chapitre est une proposition Paid distincte qui exige une confirmation de l’auteur.

Sélectionnez un chapitre ou indiquez son numéro dans le message. Le routeur reçoit au plus deux extraits sauvegardés (les 1 200 premiers caractères chacun) ; il ne peut inventer ni modifier un passage indisponible. Un passage hors extrait est explicitement refusé ; une réécriture entière exige une demande explicite distincte puis confirmation. La limite globale existante d’entrée s’applique toujours. Avant de confirmer une réécriture entière, vérifiez la consigne affichée : elle est transmise à la génération de prose de ce chapitre exact.

Les cartes de préparation interrompue affichent l’erreur sauvegardée et l’action éligible de **renvoi** ou de **nouvelle tentative après résultat incertain**. Le renvoi conserve la même requête ; réessayer après un résultat prestataire inconnu demande une confirmation distincte, car un autre appel payant peut avoir lieu. Le serveur réserve l’association de remplacement avant les effets. Clics répétés/rechargement observent la même commande ; un envoi non confirmé n’est jamais réessayé silencieusement. Aucune préparation récente étrangère n’est adoptée.

Une illustration de livre réussie remplace celle stockée pour le chapitre, contrairement aux candidats BD qui exigent encore **Garder cette version**. Vérifier/actualiser recharge les images modifiées même si leur URL authentifiée ne change pas ; un remplacement échoué conserve la réussite précédente. Changer de chapitre/projet écarte téléchargements tardifs et erreurs associées. L’historique présente le résultat propre à chaque proposition, pas l’état d’une génération ultérieure du même chapitre.

L’illustration d’un chapitre et la demande d’images restantes sont aussi des propositions Paid. Vérifiez les IDs exacts des chapitres sauvegardés et confirmez explicitement. Le service de livre, les budgets de prose/images et les traces du propriétaire restent ceux existants. Confirmation répétée et actualisation observent uniquement la requête exacte corrélée ; une opération réservée incertaine n’est jamais redistribuée. Ajout/renommage/retrait de personnages, liaison à la distribution d’un chapitre et rattachement d’une référence déjà téléversée sont disponibles. La modification directe des consignes d’apparence reste propre aux BD, car le parcours de génération des livres ne consomme pas ces données de bible visuelle. Les opérations BD de case/mise en page/continuité/relecture n’ont pas d’équivalent livre.

| Point d’entrée | Expérience utilisateur |
| --- | --- |
| `/` | Accueil authentifié de l’atelier ; les liens de création ouvrent le Studio. |
| `/projects` | Bibliothèque privée des BD et des livres ; chaque carte ouvre le Studio. |
| `/studio`, `/studio?type=book`, `/studio/{projectId}` | Boîte à idées des deux formats, ou assistant et vue de lecture d’une BD/d’un livre sauvegardé. Les paramètres facultatifs `inspire` et `board` s’appliquent comme décrit plus haut. |
| `/new`, `/new/book` | Liens historiques : redirection par remplacement vers `/studio` et `/studio?type=book` ; `inspire=true` est conservé. |
| `/projects/{projectId}`, `/projects/{projectId}/book` | Liens historiques : redirection par remplacement vers `/studio/{projectId}`. |
| `/projects/{projectId}/boards/{boardId}` | Lien historique : redirection par remplacement vers `/studio/{projectId}?board={boardId}`. |
| `/boards/new`, `/boards/new?generationId={boardId}` | Liens historiques. Sans identifiant : `/studio`. Avec un identifiant, la planche est recherchée uniquement dans votre propre bibliothèque (au plus 32 projets BD sont examinés) et s’ouvre sur `/studio/{projectId}?board={boardId}` ; si aucun de vos projets ne la contient, une erreur explicite s’affiche au lieu d’une supposition. |

Les redirections historiques exigent une connexion, sont limitées au propriétaire connecté et n’appellent aucune API pour les routes simples. Les anciens signets continuent donc de fonctionner, mais aucun écran classique ne se cache derrière eux.

Connectez-vous avec Microsoft Entra ID avant d’utiliser l’atelier. Les métadonnées des projets, références, cases, planches et illustrations sont accessibles via l’API authentifiée. Il n’existe pas de partage public des artefacts.

Le thème clair ou sombre suit d’abord la préférence du navigateur. Un choix explicite est enregistré localement. Les illustrations de la bibliothèque représentent le format du projet ; ce ne sont pas des couvertures générées par IA.

### Capacités sans équivalent dans la conversation

Les écrans classiques retirés proposaient plusieurs contrôles que le Studio ne remplace pas. C’est une limite explicite et un suivi possible décidé par le propriétaire, pas une revendication de parité :

- les champs libres du brief (public, genre, format, nombre de cases, sens de lecture) ;
- l’objectif, l’obstacle et le changement par scène, ainsi que les champs par case (enseignement, fonction, continuité, transition, prompt d’image) ;
- l’ajout, le retrait ou la réorganisation des cases ;
- un mode autonome de « plan de livre sans personnages » et un contrôle explicite du nombre de chapitres ;
- l’interface de décision de continuité et l’interface manuelle de réaffectation du storyboard ;
- les interfaces côté client de rythme, de conseils éditoriaux et de bible visuelle, ainsi que le rapport d’impact de la bible visuelle ;
- le compositeur manuel de prompts de planche libre, case par case ;
- les synthèses d’exécution créative et les badges de traces IA. Les traces sont toujours conservées et renvoyées par l’API, mais aucun écran Web ne les affiche.

Le Studio fonctionne à la place avec son registre de 22 intentions (lectures, propositions bornées, préparation, actions de narration/d’export, rattachement, lecture de la continuité, relecture du scénario et demandes de génération ; consultez la [conception du Studio](assistant-studio.fr.md)). Toutes les routes et tous les services d’API subsistent ; les adaptateurs déterministes du Studio, les jobs, les exports, les tests et tout autre client les utilisent encore. Le client Web n’appelle plus les routes qui servaient les écrans retirés.

Les projets créés avant ce changement s’ouvrent dans le Studio sans réinitialisation des données : scénarios de première version aux champs manquants, projets implicites de planche libre sans scénario, projets partiellement préparés, livres sans plan ni état de démarrage et journaux absents sont couverts par des tests de formes persistées synthétiques. Un scénario de BD enregistré mais incomplet ne fait plus échouer la vue d’ensemble du projet ; les options de mise en page ne sont simplement pas proposées tant que le scénario n’est pas complet. Un état enregistré non pris en charge (schéma inconnu de journal, de conversation, de préparation ou de bible visuelle) échoue explicitement avec un HTTP 409 (`project_data_invalid` ou `conversation_invalid`) et n’est jamais réinitialisé silencieusement.

## Vue d’ensemble fonctionnelle

![Bibliothèque privée, boîte à idées du Studio, génération de BD mise en file après confirmation de l’auteur, et planification des livres suivie d’actions confirmées par chapitre](images/functional-workflow.svg)

La [source Excalidraw modifiable](images/functional-workflow.excalidraw) accompagne ce schéma. Le schéma décrit le parcours réduit au Studio ; le texte et les diagrammes ci-dessous font toujours foi. Les flux ci-dessous distinguent les traitements en arrière-plan des actions qui nécessitent de laisser la page ouverte.

## Dicter du texte dans les BD et les livres

Lorsque la fonction est activée dans une région Azure et un navigateur compatibles, **Dicter** apparaît à côté de la boîte à idées du Studio (BD ou livre, sur `/studio`) et du champ de message d’un projet sauvegardé. Les champs du scénario, les champs de chapitre, les titres, noms de personnages, prompts d’images et textes de lettrage n’ont pas de dictée.

Le navigateur doit disposer d’une origine sécurisée, d’AudioWorklet et d’une insertion de texte native annulable. Sinon le contrôle est masqué et la saisie manuelle reste inchangée.

Placez le curseur ou sélectionnez du texte, puis activez **Dicter** à la souris, avec Entrée ou Espace. C’est un bouton à bascule : activez **Arrêter la dictée** pour terminer. Un minuteur et un indicateur textuel signalent l’enregistrement. Une annonce polie avertit à 4:30 et la capture s’arrête automatiquement à cinq minutes. Une seule dictée/transcription est active à la fois. Le microphone est arrêté avant l’envoi.

MAI-Transcribe insère un texte lisible au curseur, remplace uniquement la sélection et rend le focus au même champ. La liaison Blazor habituelle reçoit la modification. **Ctrl+Z** retire l’insertion via l’historique d’annulation natif du navigateur ; corrigez les erreurs de reconnaissance avant d’envoyer. Un `maxlength` existant est respecté, avec un avertissement si la transcription est tronquée (2 000 caractères pour la boîte à idées et le champ de message du Studio). La dictée ne sauvegarde, ne prépare, n’approuve et ne génère rien : utilisez ensuite les actions distinctes existantes.

Le refus du microphone, son absence/le silence, les quotas et les indisponibilités temporaires produisent des alertes françaises spécifiques ; la saisie reste possible. Après un échec récupérable, choisissez **Réessayer la transcription**, en respectant un éventuel `Retry-After`, ou **Abandonner**. L’audio reste uniquement en mémoire du navigateur, au plus dix minutes, puis disparaît après réussite, abandon, retrait du chapitre/composant ou navigation. La fonction désactivée ou un navigateur incompatible masque le contrôle sans changer la saisie. Consultez la [confidentialité](responsible-ai.fr.md#quelles-données-la-dictée-traite-t-elle) et le [déploiement](deployment.fr.md#dictée-vocale).

## Écouter une planche, une case ou un chapitre de livre

Dans le Studio, **Écouter** dans le panneau de la planche ouvre les contrôles de narration de la planche sauvegardée ; **Écouter la planche** la lit dans l'ordre des cases. Demander à l’assistant d’ouvrir la narration d’une case (l’action `open_narration`) ouvre **Écouter la case N**, qui lit seulement cette case. **Mettre en pause**, **Arrêter** et **Vitesse** (0,75×, 1×, 1,25×, 1,5×, 2×) contrôlent la lecture sans nouvelle synthèse. Seule la vitesse est mémorisée dans le stockage du navigateur. Rien ne démarre automatiquement. L’ancienne visionneuse plein écran a été retirée avec l’onglet Résultat classique.

**Lire la transcription** expose le texte exact prononcé sans nécessiter d'audio : en-tête de la case, instant représenté et action visible approuvés, puis légendes et dialogues dans l'ordre du lettrage, avec les noms des locuteurs connus. Si le scénario a changé depuis l'approbation de la planche, la description utilise le prompt de case enregistré par l'auteur, jamais un scénario ultérieur ni le prompt effectif d'image enrichi par le système. La case ou le passage courant reçoit un repère textuel et `aria-current` ; les images sont reliées à leur alternative textuelle. Fermer la visionneuse rend le focus et arrête la lecture.

Pour un livre, **Écouter le chapitre** dans la vue chapitre du Studio lit l'en-tête et la **prose enregistrée** du chapitre choisi, en passages de 4 000 caractères au plus, sans couper de mot. Résumé, continuité, évolution des personnages et consignes d'illustration/prose ne sont pas lus ; les illustrations ne sont pas décrites. Un chapitre vide ou non enregistré explique pourquoi la lecture est désactivée. Au-delà de 30 000 caractères normalisés, un chapitre ne peut pas être narré.

Les alertes françaises distinguent un contenu modifié (recharger la planche/le chapitre), trop de demandes (patienter), un refus de lecture du navigateur (cliquer à nouveau) et une indisponibilité temporaire. La transcription reste accessible si l'audio est désactivé ou échoue. Changer de chapitre, naviguer, retirer le lecteur ou `pagehide` arrête l'audio et libère les passages/URL d'objet temporaires. Un seul passage est préchargé à l'avance ; une nouvelle lecture réutilise les passages uniquement dans la session courante du navigateur.

La mention visible **Voix de synthèse (MAI Voice), générée par IA** identifie la voix synthétique. MAI-Voice est en préversion publique sans SLA, non recommandé pour la production. Il n'y a ni repli vers une voix du navigateur, ni audio persisté, ni analyse d'image, ni appel supplémentaire pour écrire une narration. Consultez la [confidentialité](responsible-ai.fr.md#quelles-données-la-narration-traite-t-elle) et le [déploiement](deployment.fr.md#narration-vocale).

## Créer une BD

1. Ouvrez `/studio` (ou choisissez **Nouvelle BD**), saisissez l’idée et gardez le type d’histoire BD. **Démarrer et préparer ma BD** crée le projet et consent à une préparation uniquement textuelle de votre idée d’origine. Aucune image n’est demandée.
2. Suivez la carte **Préparation** dans la conversation (consultez [Tout préparer avec MAI](#tout-préparer-avec-mai)). Le résultat est un scénario enregistré, des personnages nommés et un storyboard **non approuvé**, affichés en lecture seule dans le panneau du Studio avec des pastilles pour les photos manquantes.
3. Demandez des retouches bornées dans la conversation ([Retoucher une BD par la conversation](#retoucher-une-bd-par-la-conversation)) et joignez au besoin des références PNG/JPEG avec le trombone. Il n’y a pas de formulaire de scénario, de storyboard ou de personnage.
4. Demandez de créer la planche. L’assistant crée une **proposition payante uniquement** ; votre clic sur sa confirmation approuve le storyboard affiché et met en file la planche guidée ([Confirmer l’illustration et conserver une version](#confirmer-lillustration-et-conserver-une-version)).
5. Suivez la progression dans le panneau du Studio, qui interroge le statut enregistré de la planche toutes les cinq secondes : chaque image apparaît dès que la case est enregistrée, sans attendre la planche composée. Vous gardez le choix de la version qui reste sélectionnée.
6. Relisez les versions des cases, modifiez le [calque de lettrage](#modifier-le-lettrage-dune-planche) facultatif, écoutez la planche, puis exportez le PNG ou un [EPUB](#exporter-un-livre-numérique-epub).

Le Web ne propose plus de compositeur de planche libre, de soumission « planche libre » ni l’ancien parcours d’ébauche de prompts. L’API les accepte toujours (`POST /api/generations` et la route d’ébauche), et les planches créées ainsi, y compris les projets implicites de planche libre, s’ouvrent dans le Studio avec leurs versions, leur narration, leur lettrage et leurs exports.

Les références guident l’identité visuelle sans garantir la cohérence. Avant la mise en file, les nouvelles soumissions figent les prompts relus, le contexte, la mise en page, les noms et descriptions des personnages sélectionnés, les octets de référence et les paramètres de génération. Modifier un personnage ou remplacer ou supprimer une référence n’affecte que les futures soumissions. Les versions enregistrées affichent les sélections acceptées. Les anciennes versions sans instantané continuent à lire les métadonnées courantes et ne prétendent pas disposer d’entrées figées.

Les exécutions acceptées conservent leurs copies privées des références jusqu’à la suppression définitive du projet. Supprimer le personnage ou la référence source n’efface pas ces copies. Les détails de génération fournissent les identifiants d’exécution et de tentative, les versions du déploiement et du modèle de mise en page, les paramètres et les empreintes des références, sans exposer de chemins de blobs privés. Une version réelle de modèle inconnue reste inconnue. Des entrées reproductibles ne garantissent pas des résultats identiques : les modèles peuvent évoluer et leurs sorties ne sont pas déterministes.

### Tout préparer avec MAI

L’action d’idée du Studio (**Démarrer et préparer ma BD**) crée le projet et lance une préparation `Kickoff` durable et uniquement textuelle sur la file de préparation existante. Vous pouvez quitter puis rouvrir le projet : la même étape est retrouvée dans la conversation enregistrée, avec une actualisation automatique tant qu’elle est en cours et **Actualiser la conversation et les états sauvegardés** au besoin. Aucune photo n’est envoyée à la préparation. Si l’idée n’a pas été envoyée avec le clic initial, une proposition de l’assistant affiche **Confirmer la préparation**, qui est le consentement explicite ; rien n’est mis en file avant. La préparation demande une proposition au créateur et au plus une réparation de format, sans variantes ni relecture facultative. Les appels textuels peuvent être facturés ; **aucune image n’est demandée avant que vous confirmiez une proposition d’illustration**.

Au niveau de l’API, l’idée est limitée à 10 000 unités de code UTF-16 et l’entrée de préparation encodée à 32 768 octets (l’idée est comptée deux fois avec le brief et le contexte visuel, et certaines écritures occupent plus d’octets) ; la boîte à idées du Studio elle-même accepte au plus 2 000 caractères. Ces limites ne modifient pas la planification des livres.

Le worker prépare des personnages nommés et une proposition de scénario. À la fin de l’étape, l’API ne l’applique atomiquement que via le point d’accès de préparation lié au consentement : nouveaux personnages, scénario en révision 1 et storyboard **non approuvé** en révision 1. Cela ne réussit que si aucun scénario ni storyboard n’a été enregistré et si le contexte enregistré et l’ensemble complet des identifiants/noms des personnages existants correspondent encore. Aucun ajout partiel de personnages ne subsiste en cas d’échec. Le storyboard initial suit le modèle du Studio et le sens de lecture enregistré, comprend le cadrage et des zones de texte provisoires uniquement en présence de dialogue, et ne crée ni bible visuelle ni faits de continuité. C’est un point de départ, pas un récit dont la qualité aurait été approuvée, et le storyboard du Studio est en lecture seule : demandez les retouches dans la conversation.

Avant qu’une planche existe, la carte **Préparation** de la conversation affiche l’état de la préparation (« Scénario, personnages et storyboard · aucune illustration »). Pour continuer :

1. Lisez le scénario et le storyboard enregistrés dans le panneau du Studio ; des pastilles signalent les personnages sans référence.
2. Téléversez facultativement des références PNG/JPEG avec le trombone (jusqu’à 10 Mio chacune). Ces photos servent uniquement de références à l’illustration ultérieure, pas à la préparation textuelle.
3. Demandez des retouches (par exemple le nom d’un personnage ou un dialogue) comme décrit dans [Retoucher une BD par la conversation](#retoucher-une-bd-par-la-conversation).
4. Demandez de créer la planche et confirmez la proposition **payante**. Seul ce clic approuve les révisions affichées du scénario/storyboard et soumet le parcours d’illustration guidée ; l’approbation elle-même n’appelle aucun modèle. L’absence de photos n’est pas bloquante, mais la proposition rend explicite le nombre d’images et l’apparence peut varier.

Une proposition obsolète ou une révision modifiée bloque la soumission : actualisez et demandez une nouvelle proposition. Une soumission non confirmée exige de vérifier les planches existantes avant une nouvelle confirmation. Dès qu’une planche existe, elle s’affiche dans le panneau du Studio avec sa propre progression, ses alertes de complétude et ses téléchargements.

Les préparations en échec, refusées, expirées, inconnues ou obsolètes conservent les personnages, le scénario et le storyboard du projet. Actualiser la conversation du Studio lit l’étape enregistrée et, si elle est terminée, l’applique de façon idempotente avec le consentement déjà enregistré ; cela ne lance jamais une nouvelle préparation et ne renvoie jamais un envoi non confirmé. Le Web n’expose plus les boutons explicites de renvoi, de nouvelle tentative et d’application de l’ancienne carte de préparation pour les BD ; les routes d’API correspondantes subsistent (consultez le [contrat du créateur](comic-script-creator.fr.md#préparation-kickoff-de-lassistant) et les [limites de reprise et de budget](architecture.fr.md#préparation-de-bd-en-arrière-plan)). Une tentative `Unknown` peut déjà avoir été facturée ; une nouvelle étape bornée ne peut démarrer que si aucun scénario ni storyboard n’est enregistré (révision 0). Une application terminée est mémorisée et n’est pas rejouée sur des modifications ultérieures ; le travail enregistré n’est jamais écrasé.

### Scénario, storyboard et bible visuelle dans le Studio

L’éditeur de scénario classique, les propositions de scénario (une proposition ou deux variantes), la préparation Creator en arrière-plan, le panneau de conseils éditoriaux, les actions éditoriales ciblées, les éditeurs de storyboard et de rythme, l’éditeur de continuité, l’éditeur de bible visuelle et le rapport d’impact de la bible visuelle ont été retirés de l’interface Web. Leurs routes d’API, leurs règles de validation et leurs données persistées subsistent ; consultez l’[architecture](architecture.fr.md#surface-web-uniquement-studio) pour les contrats. Le Studio ne les couvre que comme suit :

| Ancien écran classique | Studio aujourd’hui |
| --- | --- |
| Éditeur de scénario, propositions de scénario, préparation Creator en arrière-plan | Pas de formulaire. Un premier scénario provient de la préparation Kickoff ci-dessus. Les modifications bornées de texte passent par les retouches de la conversation : remplacer un texte, raccourcir un dialogue, rendre une scène plus visuelle, renforcer la fin. Modifier l’ensemble du scénario, les champs de scène/case ou la liste des cases n’est pas possible. |
| Conseils éditoriaux facultatifs | Demander de relire le scénario lit la relecture enregistrée. S’il n’en existe pas, le bouton distinct **Lancer une revue du scénario (appel payant)** exige votre clic explicite. Acceptez ou ignorez les constats uniquement via leurs boutons : un constat est un conseil, pas une modification ni une approbation, et sa confiance est un jugement de modèle non calibré. Une relecture enregistrée est réutilisée pour la même révision du scénario, le projet conserve au plus 20 relectures, et une relecture en échec ou indisponible n’est pas une relecture vide réussie. |
| Actions éditoriales ciblées et leur annulation éditoriale | Cartes de retouche de la conversation avec les champs avant/après, l’incidence et l’annulation gardée du journal, comme décrit dans [Retoucher une BD par la conversation](#retoucher-une-bd-par-la-conversation). |
| Brouillon de storyboard, variantes de rythme, réaffectation manuelle et approbation | Le storyboard est affiché en lecture seule. Un changement de mise en page est une proposition qui attend **Appliquer**. Le storyboard n’est approuvé que par votre clic sur la confirmation d’une proposition de génération payante. Il n’y a ni réaffectation manuelle ni interface de rythme. |
| Éditeur de continuité | Demander de vérifier la continuité lit uniquement les faits de continuité enregistrés et signale les faits manquants ou obsolètes ; l’absence de constat n’est pas un certificat de santé. Il n’y a pas d’éditeur. Une nouvelle soumission guidée fige toujours les faits enregistrés applicables. |
| Éditeur de bible visuelle, sélection de consignes et rapport d’impact | L’apparence écrite d’un personnage peut être modifiée par la conversation. Il n’y a ni éditeur de bible, ni sélection de consignes, ni rapport d’impact ; une planche conserve toujours les entrées de bible visuelle figées lors de sa soumission, et les modifications ultérieures de la bible ne régénèrent jamais d’illustration. |

Aucun de ces parcours n’ajoute, ne déplace ni ne retire de cases, ne régénère d’image et ne sélectionne d’illustration de lui-même.

Ce que soumet la confirmation de génération du Studio (illustration guidée) est inchangé au niveau de l’API. Elle ne met en file que les cases placées du storyboard enregistré, en conservant leur sens de lecture et en laissant vides les emplacements inutilisés. Chaque case placée exige une consigne visuelle enregistrée, une action visible ou un instant représenté (utilisés dans cet ordre) ; la soumission est bloquée, avec les cases nommées, tant qu’il en manque une. L’API ajoute le cadrage du scénario et les notes de cadrage du storyboard enregistrés, et utilise les personnages sélectionnés dans le scénario. Elle ne réécrit pas les prompts et n’utilise ni dialogues structurés ni contexte libre. Lorsque la limite du prompt le permet, elle demande une illustration sans texte et une zone dégagée dans le rectangle prévu pour le texte, s’il existe ; le modèle d’image peut malgré tout inclure du texte indésirable ou ignorer cette zone. Une approbation autorise une soumission : si la requête est obsolète ou déjà utilisée, actualisez ; si un téléversement ou une mise en file a échoué ou si la réponse a été perdue, vérifiez les planches du projet avant de confirmer à nouveau. Une planche enregistrée conserve ses révisions d’origine du scénario/storyboard, et les modifications ultérieures ne changent ni sa mise en page acceptée ni ses entrées. Comme le storyboard du Studio est en lecture seule, corrigez une description visuelle manquante par une retouche dans la conversation, puis demandez une nouvelle proposition.

### Mises en page et limites

| Mise en page | Cases | Disposition |
| --- | ---: | --- |
| Standard | 6 | Trois rangées de deux cases. |
| Storyline | 3 | Une rangée de trois cases. |
| Dynamic 1 | 5 | Deux cases, une case pleine largeur, puis deux cases. |
| Dynamic 2 | 5 | Une case pleine largeur, puis deux rangées de deux cases. |

En mode libre, sans modèle de mise en page explicite, l’API accepte de un à huit prompts de case non vides. Un modèle explicite impose son nombre exact de cases. En mode guidé, le storyboard sauvegardé détermine les emplacements occupés. La description d’une ébauche accepte de 1 à 10 000 caractères. Les références PNG ou JPEG peuvent atteindre 10 Mio ; la limite de requête HTTP inclut aussi le surcoût multipart.

### Flux de traitement des planches

```mermaid
flowchart TD
    Idea[Boîte à idées du Studio - Démarrer et préparer] --> PrepQueue[File textuelle existante - Kickoff]
    PrepQueue --> Proposal[Le worker enregistre la distribution et une proposition de scénario]
    Proposal --> Apply[Application liée au consentement à l’actualisation du Studio]
    Apply --> Ready[Distribution, scénario et storyboard non approuvé enregistrés - aucune image]
    Ready --> Review[Lire le storyboard, retoucher par la conversation, ajouter des photos facultatives]
    Review --> Final[Demander de créer la planche - relire la proposition payante]
    Final --> Approve[Confirmer : approuver les révisions affichées et soumettre la planche guidée]
    Approve --> Validate{Entrées valides pour l’API ?}
    Validate -->|Non| Correct[Afficher l’erreur et corriger]
    Correct --> Review
    Validate -->|Oui| Queue[Enregistrer la planche Pending et la mettre en file]
    Queue --> Worker[La tâche de fond sous budget passe à Processing]
    Worker --> Prepare[Préparer les prompts effectifs et références]
    Prepare --> Panel[Générer les cases dans les budgets global et par opération et la limite de concurrence]
    Panel --> Result{Résultat de la case}
    Result -->|Image produite| Save[Enregistrer le PNG et l’état]
    Result -->|Échec transitoire| Retry{Nouvelle tentative possible ?}
    Retry -->|Oui| Wait[Respecter Retry-After ou attendre un délai borné]
    Wait --> Panel
    Retry -->|Non| Placeholder[Enregistrer l’erreur et un emplacement réservé]
    Result -->|Échec permanent ou rejet de sécurité| Placeholder
    Save --> Settled{Toutes les tâches de case sont terminées ?}
    Placeholder --> Settled
    Settled -->|Non| Other[Les autres cases continuent]
    Settled -->|Oui| Compose[Composer et enregistrer le PNG de la planche]
    Compose --> Completed[Passer à Completed et récupérer les artefacts via l’API]
    Save -.-> Poll[Le Studio lit l’état enregistré toutes les 5 secondes pendant Pending ou Processing]
    Poll -.-> Scenes[Le Studio affiche chaque image de case enregistrée disponible]
    Worker -->|Échec non géré de la tâche ou de la persistance| Failed[Enregistrer l’échec et permettre une nouvelle livraison]
```

Le traitement et la complétude du résultat sont distincts. Les états `Pending`, `Processing`, `Completed`, `Failed` et `Canceled` conservent leur sens : une planche `Completed` peut contenir des cases `Failed`, remplacées par des emplacements réservés. La fin du traitement ne signifie pas que chaque scène a produit une image. Un échec isolé n’annule pas les autres cases. Le [harnais créatif](creative-harness.fr.md) distinct enregistre les limites d’exécution, la revue des candidats et l’intervention sans changer ces états de traitement.

Le panneau de planche du Studio affiche la planche enregistrée sélectionnée avec une ligne de comptage (**illustrations disponibles** et échecs) et le résumé du budget courant. Une planche partielle de six cases avec quatre images et deux échecs conserve les deux autres emplacements comme emplacements réservés dans le PNG composé. Ces comptages décrivent la disponibilité des artefacts, pas leur qualité ni leur approbation éditoriale. La sélection explicite d’un candidat de case est suivie séparément ; l’approbation éditoriale de toute l’histoire n’est pas implémentée. La bande d’état de l’ancien onglet Résultat (**Planche incomplète**), le détail des échecs et le téléchargement individuel des cases ne sont plus affichés dans l’interface Web ; le diagnostic enregistré de chaque case reste dans les réponses de l’API.

- **Attente en file :** l’API a enregistré l’état `Pending`, le traitement n’a pas démarré.
- **Limitation du fournisseur :** le diagnostic enregistré de la case signale la limite de requêtes et l’attente automatique entre tentatives. Si les tentatives sont épuisées, il invite à réessayer avec une nouvelle version plus tard.
- **Échec technique :** une explication prédéfinie et sûre propose de générer une nouvelle version.
- **Rejet de sécurité du contenu :** la zone des versions par case du Studio invite à reformuler la scène ; une nouvelle tentative à l’identique n’est pas proposée. Les contrôles de sécurité ne sont pas contournés.

Les illustrations accessibles restent visibles dans le storyboard du Studio, même si d’autres cases ou la composition échouent. Le PNG assemblé se télécharge depuis **Exporter** une fois composé et peut contenir des emplacements réservés. En l’absence de catégorie d’incident enregistrée, une explication technique générique remplace les anciennes informations du fournisseur.

Fermer la page n’interrompt pas la génération. Rouvrez le projet pour retrouver les mêmes comptages durables et diagnostics de cases. Le Studio n’a pas de client poussé : tant que la planche est en attente ou en traitement, il lit l’état enregistré toutes les cinq secondes, ce qui rattrape le travail manqué et détecte la composition finale. Le hub de notifications de l’API et les éditeurs Service Bus existent toujours mais n’ont actuellement aucun abonné Web. Un téléchargement d’artefact échoué ne modifie pas les comptages enregistrés des cases et ne bloque pas les autres images ; l’actualisation périodique réessaie les téléchargements manquants. Aucun rafraîchissement manuel n’est nécessaire en fonctionnement normal.

La file peut redélivrer les tâches dont l’échec n’a pas été géré. Au redémarrage d’une planche inachevée, les cases terminées sont réutilisées si leurs blobs existent. Une planche définitivement `Completed` n’est pas automatiquement rejouée, même si des cases ont échoué.

### Réessayer ou réviser une case

Pour les planches enregistrées avec des entrées figées, l’éditeur propose des actions ciblées :

Pour les planches enregistrées avec des entrées figées, la zone **Versions, sélection et nouvelles tentatives par case** du panneau du Studio propose des actions ciblées :

1. **Proposer une reprise payante** d’une case en échec réutilise les entrées acceptées de cette version en échec et tout prompt effectif enregistré. Elle crée une proposition payante d’une seule image que vous confirmez séparément, et ne demande aucune image pour les autres cases. Un rejet de sécurité n’offre aucune nouvelle tentative à l’identique et exige une reformulation, y compris pour un échec technique antérieur dont le prompt a été rejeté depuis.
2. **Reformuler la case** (jusqu’à 4 000 caractères), puis **Proposer cette reformulation payante**, prépare une autre version de la case avec le prompt de scène révisé. Ce texte est utilisé littéralement, sans réécriture automatique ; les personnages acceptés, les octets de référence, les réglages et la mise en page de la planche sont inchangés. Votre brouillon est conservé quand vous changez de planche ; les autres modifications en attente ne sont pas incluses.
3. Consultez l’état de chaque version et si elle est sélectionnée. L’image précédente réussie reste sélectionnée et accessible tant qu’un candidat est en cours ou en échec.
4. Choisissez explicitement **Conserver cette version** (ou **Restaurer cette version** pour la sélection précédente) pour utiliser une version réussie sur la planche. Le worker recompose à partir des cases sélectionnées sans générer d’images. Aucune version n’est remplacée silencieusement par un candidat qui arrive. Après une réponse incertaine, **Vérifier la sélection sauvegardée** lit la sélection enregistrée ; rien n’est renvoyé automatiquement.

Une seule commande de case ou de composition peut être active par planche. En cas de conflit, actualisez la page : le travail d’un autre onglet n’est pas écrasé. Fermer la page n’annule pas le travail accepté ; rouvrir restaure l’historique des versions et la sélection. Après une interruption de soumission ou de mise en file, actualisez l’historique de génération en lecture seule : le Studio observe la commande enregistrée et ne republie jamais un envoi réservé mais non confirmé (la détection des doublons de la file peut aussi retarder une republication dans les dix minutes).

Les anciennes planches sans entrées conservées restent lisibles, narrables et exportables, mais les actions ciblées ci-dessus ne leur sont pas offertes ; créez une nouvelle version de planche pour activer le travail ciblé sur une case. Si une recomposition échoue, l’ancien PNG assemblé est conservé ; sélectionnez de nouveau la version réussie voulue pour relancer la composition. L’export EPUB attend une composition réussie de la sélection courante pour ne pas exporter silencieusement l’ancienne planche.

Les identifiants de tentative stables et les points de contrôle durables évitent de produire de nouveaux artefacts pour un doublon déjà traité et permettent de réutiliser les PNG sauvegardés. Ils ne garantissent **ni un seul appel au fournisseur ni une seule facturation**. Un délai dépassé après acceptation de la requête mais avant l’enregistrement de l’image laisse un résultat incertain ; réessayer peut déclencher une nouvelle requête.

### Modifier le lettrage d'une planche

L’éditeur de lettrage spatial est conservé volontairement (décision D4) : la conversation ne place pas le texte dans l’espace. Sur une planche enregistrée du panneau du Studio, choisissez **Modifier le lettrage de la planche** ; lorsqu’une seule case illustrée est sélectionnée, **Lettrage de la case N** ouvre l’éditeur sur cette case. L’éditeur se charge à la demande. Créez un calque vide (**Créer un calque vide**) ou importez explicitement les dialogues conservés lors de la soumission de la planche guidée (**Importer les dialogues approuvés**). L’importation utilise les dialogues et les intervenants approuvés pour cette planche, pas le scénario courant. Sur les planches anciennes ou libres sans dialogues conservés, commencez par une saisie manuelle. Si les dialogues dépassent les limites de l’éditeur, l’importation est indisponible plutôt que tronquée.

Sélectionnez une case, ajoutez une bulle ou un cartouche, puis modifiez son texte et son placement. Les positions et les dimensions sont exprimées en millièmes de la case ; les blocs numérotés montrent le placement et l’ordre de lecture, pas le résultat typographique final. Une bulle peut afficher le nom d’un intervenant conservé et pointer sa queue vers un ancrage distinct. La taille de police va de 10 à 150 millièmes du côté le plus court de la case. Utilisez les boutons d’ordre de lecture (**Lire plus tôt**, **Lire plus tard**) pour avancer ou reculer les blocs ; en cas de chevauchement, les derniers blocs sont dessinés par-dessus les précédents. Une planche accepte jusqu’à 64 blocs, 16 par case, 2 000 unités de code UTF-16 par bloc et 16 000 pour l’ensemble des blocs.

Enregistrez explicitement avec **Enregistrer le lettrage**, puis rouvrez la même planche pour reprendre. Le travail non enregistré est protégé : tant que le calque comporte des modifications non enregistrées, le sélecteur de planche sauvegardée et **Fermer le lettrage** sont désactivés et quitter le Studio demande une confirmation. Si un autre enregistrement a été validé entre-temps, l’éditeur conserve vos modifications locales à l’écran et vous demande de recharger avant de réenregistrer. L’enregistrement est indisponible pendant l’illustration. Après un enregistrement, le Studio actualise le PNG avec lettrage, et **Télécharger le PNG** (dans **Exporter**) utilise la même image du calque enregistré sur l’assemblage courant. Si les illustrations sélectionnées changent, attendez le nouvel assemblage avant de télécharger le résultat à jour. Sans bloc, le PNG reste sans lettrage. Le lettrage est un calque facultatif : il n’appelle aucun modèle, ne met rien en file et ne modifie ni les entrées acceptées ni les illustrations sélectionnées. Les exports de cases individuelles et EPUB restent inchangés.

Le moteur renvoie le texte à la ligne avec les polices DejaVu Sans fournies, y compris les accents français. L’ancien réglage avec empattements utilise la police sans empattement et affiche un avertissement ; la composition des écritures complexes et la couverture Unicode complète ne sont pas prises en charge. Si l’aperçu signale un texte coupé par un bloc (**du texte ne tient pas**), des caractères remplacés, une illustration manquante, un repli de police ou un bloc hors de la zone de texte approuvée, le Studio affiche **Lettrage à vérifier avant de télécharger le PNG** avec une ligne par bloc. Ajustez le placement ou la taille de police, puis enregistrez à nouveau. L’ancien signalement manuel d’un texte incrusté dans une case sélectionnée a été retiré avec l’éditeur d’illustration.

### Limites d’exécution et diagnostic des étapes

Le serveur limite les appels aux modèles, les tentatives d’exécution, les nouvelles tentatives par étape et la durée. Le même budget enregistré couvre les nouvelles livraisons par la file et les corrections ultérieures de cases ; ni réessayer une livraison ni rouvrir le projet ne le reconstitue. Le délai inclut la file et l’attente entre tentatives. À l’épuisement du budget, la planche enregistre un motif d’arrêt lisible et conserve les images produites plutôt que de réessayer indéfiniment. Créez une nouvelle exécution de planche si d’autres appels sont nécessaires. La sélection et la composition des cases déjà enregistrées ne consomment pas le budget d’appels.

Le panneau du Studio affiche un résumé **Budget courant** : appels de modèle réservés et tentatives d’exécution face à leurs maxima, échéance absolue et motif d’arrêt enregistré, avec le rappel que les réservations ne sont pas une facture et que rouvrir ne les réinitialise pas. Le tableau détaillé par étape (**Étapes et limites de génération**) a été retiré de l’interface Web. Un état en cours ancien peut signaler une interruption ; les métadonnées persistées et la corrélation des exécutions, étapes et tentatives, toujours renvoyées par l’API, permettent à un opérateur de l’analyser sans lire le récit ni les prompts. Les exécutions historiques signalent explicitement leur consommation inconnue.

Une réservation peut correspondre à un appel en échec ou d’issue incertaine, pas nécessairement à une image. Les traces distinguent les résultats fournisseur **inconnus** et l’usage de jetons indisponible. Les badges de traces IA et leurs métadonnées ne sont plus affichés dans l’interface Web, bien que les traces restent persistées et renvoyées par l’API. Le coût reste indisponible en l’absence d’une source tarifaire configurée et versionnée. Voir les [budgets durables des exécutions de BD](architecture.fr.md#budgets-durables-des-exécutions-de-bd) pour les réglages, le déploiement et les limites de mesure.

### Inspecter l’exécution du harnais créatif

La section repliable **Exécution du harnais créatif** (la synthèse par exécution de l’ancien onglet Résultat) a été retirée de l’interface Web. Le registre lui-même est inchangé : l’API persiste et renvoie toujours chaque exécution de planche initiale, de candidat de case et de composition, avec les appels de modèle réservés, les tentatives démarrées et les conseils d’arrêt sûrs. Les anciennes planches peuvent ne pas avoir de registre avant l’exécution d’un nouveau travail ; aucun fait historique d’approbation ou de dépense n’est inventé.

Ce registre additionnel par exécution ne remplace ni ne reconstitue le budget partagé ci-dessus : les deux contrôles s’appliquent. Les planches initiales autorisent jusqu’à 64 appels applicatifs de modèle réservés, les candidats ciblés 8 et la composition 0. Chacune autorise au plus 5 exécutions démarrées sur l’ensemble des reprises, avec un délai de 25 minutes par exécution démarrée, aussi borné par l’échéance absolue de l’exécution logique pour le travail des modèles. Les compteurs restent consommés après interruption ; ils ne représentent ni des factures, ni l’usage de jetons, ni un budget global de projet. Les nouvelles tentatives fournisseur réservent un autre appel. Démarrer un nouveau candidat explicite crée une nouvelle exécution bornée dans le budget restant, pas une réinitialisation de l’un ou l’autre contrôle.

Le statut `AwaitingReview` signifie qu’un candidat utilisable a été enregistré, pas qu’il a remplacé l’image sélectionnée ni réussi une évaluation de qualité créative. Dans le Studio, un tel candidat apparaît dans la zone des versions de la case comme **candidate non sélectionnée** ; seule la sélection explicite enregistre `Accepted` et met en file une composition sans modèle. Un échec persistant ou des limites épuisées ne peuvent pas provoquer une boucle silencieuse infinie. Fermer la page n’annule pas le travail en file ; la reprise après interruption du worker ou échéance conserve la progression enregistrée.

Les entrées de planche fondées sur un instantané sont bornées : 16 000 caractères de contexte partagé, 4 000 par scène/prompt effectif, 16 identités sélectionnées de 2 000 caractères maximum chacune et 16 références distinctes par scène. Toute nouvelle entrée surdimensionnée est rejetée plutôt que tronquée. Le système ne possède pas encore de bibles d’attributs visuels verrouillés, de surimpressions de dialogue indépendantes, de seuil automatique de qualité bloquant, de bouton d’arrêt pour le propriétaire, ni ces limites de registre d’exécution pour les étapes de livre. La relecture facultative du scénario dans le Studio ne comble pas ces lacunes.

## Exporter un livre numérique EPUB

Utilisez **Exporter en EPUB** dans la zone d’export du Studio (**Exporter** pour une BD, **Exporter le livre** pour un livre). Le téléchargement est effectué à la demande côté frontend : l’utilisateur connecté obtient son livre directement via l’API authentifiée, sans workflow GitHub ni automatisation d’export. Terminez d’abord la génération : l’action est désactivée si le contenu est incomplet ou si un traitement est en cours. Laissez la page ouverte jusqu’au début du téléchargement de `<project-title>.epub`. Le nom du fichier est normalisé automatiquement.

- **Livres illustrés :** EPUB 3.3 à texte redistribuable, avec couverture de page de titre, titre et identifiant du projet, sommaire, texte dans l’ordre des numéros de chapitres enregistrés et illustrations PNG disponibles. La première illustration disponible figure aussi sur la couverture. Les illustrations manquantes ne bloquent pas l’export, même pour un livre sans image. Chaque chapitre exige un texte enregistré. Le texte brut et les sauts de paragraphes et de lignes sont préservés ; le HTML saisi est traité comme du texte, pas comme du balisage.
- **BD :** EPUB 3.3 à mise en page fixe avec une page par planche composée terminée, de la plus ancienne à la plus récente, puis par identifiant en cas d’égalité. Toutes les versions terminées du projet sont incluses. Les tentatives définitivement échouées ou annulées sont ignorées ; une génération réussie rétablit l’export. Il n’existe pas de champ d’ordre éditorial séparé. Chaque page reprend les dimensions réelles, les proportions et la disposition des cases du PNG, y compris les emplacements réservés.
- Les deux formats incluent un document de navigation et une date de modification. La langue est `und` (indéterminée), faute de langue enregistrée dans le projet. Aucun nom d’auteur n’est déduit du compte.
- Les images privées sont intégrées et non liées à des URL d’API authentifiées. Le téléchargement est autorisé pour le propriétaire, sans mise en cache ni nouvel artefact enregistré. Une fois téléchargé, l’EPUB est un fichier ordinaire non chiffré : gardez-le privé ou partagez-le délibérément.

Un projet vide est rejeté avec des indications sur le contenu à générer. Pour une BD, attendez la fin des traitements et disposez d’au moins une planche terminée. Un PNG de planche manquant nécessite de régénérer la planche ; réessayez en cas d’erreur de stockage transitoire. Les illustrations de livre manquantes sont simplement omises. Si une planche s’est terminée dans un autre onglet, rouvrez l’espace de travail pour actualiser son état avant d’exporter.

### Compatibilité des liseuses et validation

La prise en charge de la mise en page fixe varie. Les lecteurs réservés au texte redistribuable, dont certaines extensions EPUB de navigateur et anciennes liseuses à encre électronique, peuvent ignorer les zones d’affichage ou les métadonnées de présentation. Utilisez un lecteur prenant en charge la mise en page fixe pour les BD. Le texte d’une planche rasterisée n’est ni sélectionnable ni extractible de manière accessible, et sa police n’est pas redimensionnable. Le texte des livres peut être redistribué ; pagination et placement des illustrations dépendent du lecteur. Kindle n’ouvre pas nativement les EPUB. La conversion et l’envoi à l’appareil ne sont pas garantis par l’application.

La grille suivante décrit des **vérifications manuelles, et non une affirmation de tests effectués en CI**. Les lecteurs de bureau ne sont pas disponibles dans l’environnement automatisé.

| Lecteur | Vérifications pour les livres | Vérifications pour les BD | État de validation |
| --- | --- | --- | --- |
| Apple Books (macOS/iOS) | Ouverture, couverture, sommaire, taille du texte, illustrations, lecture hors ligne | Zone fixe, ordre des pages, adaptation portrait/paysage | À vérifier manuellement |
| Visionneuse Calibre | Ouverture, liens du sommaire, chapitres sans image | Mise en page fixe selon la version installée ; ne pas supposer que la conversion la conserve | À vérifier manuellement |
| Thorium Reader | Ouverture, sommaire, texte et images | Mise en page fixe, navigation et proportions | À vérifier manuellement |
| Lecteur à mise en page fixe (Apple Books ou Thorium) | — | Comparer chaque page à son PNG source et tester des dimensions variées | À vérifier manuellement |

Les tests automatisés couvrent la structure ZIP/conteneur, l’encodage XML, les métadonnées, l’ordre des chapitres et planches, les ressources intégrées, l’isolation des propriétaires, l’annulation et les deux mises en page. Les tests locaux facultatifs EPUBCheck 5.3.0 valident des exemples de livres et de BD sans erreurs ni avertissements, sans exporter les projets utilisateurs. L’API utilise les API .NET ZIP et XML et lit les en-têtes PNG sans décoder les images ; elle n’ajoute pas de bibliothèque d’exécution EPUB.

Pour lancer la validation facultative, installez Java 17 ou ultérieur, téléchargez et extrayez la [version EPUBCheck 5.3.0](https://github.com/w3c/epubcheck/releases/tag/v5.3.0), puis exécutez à la racine du dépôt :

```bash
export EPUBCHECK_JAR=/absolute/path/to/epubcheck-5.3.0/epubcheck.jar
dotnet test tests/MaiImageGenerator.Tests/MaiImageGenerator.Main.Tests.csproj --filter FullyQualifiedName~Epub
```

Sans `EPUBCHECK_JAR`, seuls les cas d’intégration EPUBCheck sont ignorés ; les tests du paquet et les tests unitaires sont exécutés.

## Comment une image de case est produite

```mermaid
flowchart TD
    Input[Prompt de la case et contexte] --> Rewrite{Réécriture activée ?}
    Rewrite -->|Oui| Thinking[MAI-Thinking-1 prépare le prompt effectif]
    Rewrite -->|Non| Original[Conserver le prompt d’origine]
    Thinking --> Characters[Résoudre les personnages de l’instantané accepté ou les métadonnées courantes historiques]
    Original --> Characters
    Characters --> References{Images de référence disponibles ?}
    References -->|Oui| Sheet[Construire une planche de références et des indications d’identité]
    References -->|Non| TextImage[Demander une image à partir du texte]
    Sheet --> EditImage[Demander une image guidée par les références]
    TextImage --> MAI[MAI-Image-2.7]
    EditImage --> MAI
    MAI --> Outcome{Résultat}
    Outcome -->|Image| Store[Enregistrer le PNG privé et l’état Completed]
    Outcome -->|Échec transitoire| Retry{Nouvelle tentative possible ?}
    Retry -->|Oui| Delay[Respecter Retry-After ; pour un 429 sans délai, attendre au moins 60 secondes]
    Delay --> MAI
    Retry -->|Non| Error[Enregistrer l’état Failed et une erreur visible]
    Outcome -->|Échec permanent ou rejet de sécurité| Error
    Store --> Progress[Enregistrer l’état de la case ; le Studio affiche cette image à sa prochaine lecture de l’état enregistré]
    Store --> Board[Recadrer à la taille de l’emplacement sans déformation]
    Error --> Blank[Utiliser un emplacement réservé sur la planche]
```

Les cases standard demandent des images de 1 024 × 1 024 pixels et les cases pleine largeur des images de 1 365 × 768 pixels. La composition recadre les images pour remplir les emplacements. L’aperçu et l’image source générée n’ont pas les mêmes dimensions.

## Créer un livre illustré

1. Ouvrez `/studio?type=book` (**Nouveau livre**) ou choisissez le type d’histoire livre dans la boîte à idées, saisissez l’idée source et choisissez **Démarrer et préparer mon livre**. Ce clic consent à une préparation uniquement textuelle du plan, des personnages et des scènes de chapitre.
2. Le plan de 1 à 30 chapitres est mis en file auprès du service durable de planification des livres et peut finir après la fermeture de la page. La carte **Préparation du livre** affiche son état enregistré.
3. Relisez les titres, résumés, événements liés aux personnages et notes de continuité dans le rail des chapitres et la vue de lecture. Demandez des modifications bornées du plan dans la conversation ([Travailler sur un livre dans le Studio](#travailler-sur-un-livre-dans-le-studio)).
4. Sélectionnez un chapitre et demandez son texte ou son illustration. Chacun est une proposition payante que vous confirmez ; le travail confirmé de texte et d’image s’exécute au premier plan dans l’API, pas dans un worker.
5. Répétez chapitre par chapitre, ou demandez les images restantes, ce qui est aussi une proposition distincte à confirmer.

La demande de texte inclut le plan global actuel et le texte des chapitres précédemment générés. Ce contexte ne garantit pas la cohérence. Les illustrations utilisent la scène enregistrée et, lorsqu’elles existent, les photos des personnages liés au chapitre. Elles n’illustrent pas automatiquement tout le texte.

### Préparer ensemble le livre, les personnages et les scènes

Avec le type d’histoire livre, **Démarrer et préparer mon livre** met en file une seule requête textuelle pour le plan, au plus six nouveaux personnages nommés, leurs apparitions par chapitre et une scène à illustrer par chapitre. La planification continue après navigation ou fermeture de la page. Aucun texte de chapitre ni aucune image n’est généré, et aucune photo n’est envoyée à la planification. Une scène proposée vide laisse disponible le prompt d’illustration par défaut existant. Le Studio n’a ni contrôle du nombre de chapitres ni mode « plan sans personnages ».

La carte **Préparation du livre** affiche l’état enregistré, le nombre de chapitres demandé et toute erreur et tout code enregistrés. Lire ou actualiser ne relance jamais une préparation. Si le démarrage attend encore après une minute, la carte peut proposer **Renvoyer le message enregistré**. Cette action renvoie la requête existante, sans nouvelle tentative auprès du modèle, avec un nouvel ID de livraison même si la livraison précédente a été mise en file de lettres mortes. Le dernier renvoi est enregistré avant l’envoi ; l’échec d’un ancien envoi ne peut pas l’annuler. Si l’envoi échoue, l’erreur est affichée, la préparation reste en attente et la même action redevient disponible après une minute. Si le résultat d’un appel réservé reste non confirmé après cinq minutes, le fournisseur l’a peut-être déjà exécuté et facturé. Sur un livre encore sans chapitres, **Autoriser une nouvelle préparation** exige deux confirmations explicites et démarre une nouvelle tentative avec le même nombre de chapitres. Cela peut entraîner une deuxième facturation. Aucun réessai n’est automatique et un résultat tardif de la requête remplacée ne peut ni remplacer la nouvelle tentative ni écraser votre travail.

Une sortie invalide ou des entrées modifiées n’appliquent pas partiellement le plan, les personnages et les liens et ne remplacent pas le travail de l’auteur. Kickoff ne s’exécute pas sur un plan existant. Une livraison répétée terminée ou terminale ne rejoue pas l’appel réservé. Les photos sont facultatives et ne garantissent pas la fidélité de l’identité ; rattachez les références déjà téléversées aux personnages par la conversation.

### Flux du livre et des images de chapitre

```mermaid
flowchart TD
    Idea[Boîte à idées du Studio - type livre - Démarrer et préparer] --> Plan[Mettre la planification en file]
    Plan --> Worker[Tâche dédiée au plan de livre]
    Worker --> Review[Le Studio lit le plan enregistré ; relire les chapitres et retoucher par la conversation]
    Review --> Save[L’auteur confirme une proposition payante pour l’action de chapitre]
    Save --> Choose{Action de chapitre confirmée}
    Choose -->|Rédiger| Text[L’API appelle MAI-Thinking-1 avec le plan et le texte précédent]
    Choose -->|Illustrer| Prompt[Utiliser le prompt enregistré ou en construire un pour le chapitre]
    Prompt --> References[Photos facultatives des seuls personnages liés]
    References --> Image[L’API appelle MAI-Image-2.7 avec une fiche de référence facultative]
    Text --> ProseState[Enregistrer l’état du texte, le contenu ou l’erreur]
    Image --> ImageState[Enregistrer l’état de l’image et le PNG privé, ou l’erreur]
    ProseState --> Continue[Relire et relancer séparément les étapes inachevées]
    ImageState --> Continue
    Continue --> Choose
```

### Enregistrer, reprendre et régénérer

- **Planification :** durable, mise en file et lue depuis l’état enregistré. Un envoi échoué ou non confirmé n’est repris que par les actions explicites de la carte ci-dessus, sans créer un autre projet.
- **Recréation du plan :** aucun contrôle Web ne recrée plus un plan existant ; l’opération d’API est inchangée. Elle remplace les champs du plan, et la tâche conserve les identifiants de chapitres, les liens aux personnages, le texte et les illustrations par position lorsque celle-ci existe encore ; un plan plus court retire les chapitres suivants du plan actuel. Vérifiez la cohérence des éléments conservés avec le nouveau plan.
- **Génération de texte ou d’images :** appels au premier plan dans `BookService`, sans worker. Le consentement et la corrélation des requêtes sont durables, mais ce n’est pas une garantie complète contre la perte du processus ni d’exécution unique. Gardez la page ouverte jusqu’à la fin de la requête ; la génération des images restantes n’est pas une tâche durable de livre entier.
- **Contexte de correction de la prose d’un chapitre :** au plus deux chapitres sélectionnés ou numérotés, les 1 200 premiers caractères de chacun ; les passages non vus sont explicitement refusés. La réécriture d’un chapitre entier affiche ses consignes, liées à la confirmation.
- **Résultats indépendants :** le texte et l’image ont chacun leur état et leur erreur. L’échec de l’un n’invalide pas le résultat enregistré de l’autre.
- **Remplacement, pas candidats :** une image ou un texte de livre réussi remplace le contenu enregistré. Il n’y a ni sélection de candidats de livre ni restauration de version ; l’application ne conserve pas les anciennes versions d’illustration de chapitre.
- **Différences avec les BD :** certaines capacités d’apparence, de mise en page et de relecture de continuité diffèrent volontairement pour les livres, car le parcours d’exécution existant des livres ne les consomme pas.
- **Travail non enregistré :** le Studio ne modifie le texte d’un livre que par des propositions (les changements légers s’appliquent avec une annulation gardée ; les plus importants attendent votre clic), donc il n’y a aucun champ de chapitre non enregistré. Les protections de navigation couvrent le calque de lettrage et les brouillons de reformulation non envoyés. L’état non enregistré du navigateur n’est pas un point de contrôle durable.
- **Réouverture :** retrouve le contenu enregistré et l’état des étapes. Une requête interrompue peut nécessiter un nouvel essai explicite ; les interruptions du processus du livre entier ne sont pas reprises automatiquement.

## Interpréter les échecs et les résultats

| Situation | Comportement attendu ou action |
| --- | --- |
| Titre, nombre de cases, nombre de chapitres ou référence invalide | Corrigez la saisie avant de soumettre. |
| Planche en attente prolongée | La tâche peut être en file ou entre deux tentatives. Consultez les contrôles de déploiement pour inspecter les exécutions. |
| Réponse HTTP `429` du fournisseur | Les tentatives d’image attendent le délai demandé. Cela ne signale pas nécessairement un blocage. Une case passe explicitement en échec si les tentatives sont épuisées. |
| Case bloquée | Lisez l’erreur, révisez la demande de manière appropriée et créez une version ; ne contournez pas les contrôles de sécurité. |
| Échec technique de planche | Un échec isolé peut laisser un emplacement réservé dans une planche terminée. Un échec non géré est enregistré et peut provoquer une nouvelle livraison qui réutilise les cases terminées. |
| Notifications en direct indisponibles | Le Web n’a pas de client poussé : le Studio actualise l’état de la génération active toutes les cinq secondes. Si l’avancement semble toujours ancien, vérifiez la connexion à l’API ; l’exploitation peut inspecter les liaisons de notification Service Bus, qui n’ont actuellement aucun abonné Web. |
| Échec de planification de livre | Réessayez. Une réponse de modèle invalide ne remplace pas les chapitres enregistrés. |
| Échec du texte ou de l’image d’un chapitre | Consultez l’erreur et relancez seulement l’étape concernée. |
| Identifiant de projet ou d’artefact d’un autre utilisateur | Aucun accès ne doit être accordé : l’API résout les données dans la partition du propriétaire authentifié. |

Il n’existe pas d’export PDF implémenté, d’édition collaborative, de workflow de publication ni d’engagement de support de production. L’état `Canceled` peut être enregistré, mais aucune route d’annulation n’est proposée à l’utilisateur.

Consultez le [déploiement](deployment.fr.md) pour le diagnostic opérationnel et l’[architecture](architecture.fr.md) pour les données, files, interfaces HTTP et limites de confiance.

## Référence éditoriale et de fiabilité (E01)

### Pack d’évaluation fixe et preuves actuelles

Le [corpus v1](../evaluations/comic-baseline/v1/corpus.json) rassemble **20 briefs synthétiques fixes** : récits muets, dialogues, personnages récurrents, continuité de lieux ou d’accessoires, révélations, texte dense, mises en page et exceptions stylistiques délibérées. E01-01 à E01-18 passent par l’assistant BD ; E01-19 et E01-20 conservent le parcours libre. Deux robots géométriques originaux de 96 × 96 pixels sont intégrés sous forme de PNG sans perte avec leur empreinte SHA-256, leur description et une autorisation MIT. Ils ne représentent ni personnes réelles ni personnages externes. L’initialisation extrait `pip.png` et `moss.png`, prêts à téléverser sans conversion ni service d’images.

La [grille fixe](../evaluations/comic-baseline/v1/rubric.json) définit **chaque note de 1 à 5** pour la clarté du récit, l’identité des personnages, la continuité et l’ordre de lecture. Évaluez la fidélité et la lisibilité du texte dans les constats et preuves de clarté et d’ordre de lecture, pas comme réussite technique de génération d’images. Les silhouettes, rêves, flashbacks et éclairages colorés prévus par le brief ne sont pas automatiquement des défauts.

**Aucune référence issue de mesures réelles n’est encore établie.** Le [registre des preuves](../evaluations/comic-baseline/v1/baseline-status.json) consigne les vingt briefs avec des sorties, configurations et notes explicitement indisponibles. Ce n’est pas un rapport d’évaluation terminé. Pour satisfaire les critères de preuves réelles, il faut autoriser les appels payants, conserver les résultats de manière privée, recueillir des notes humaines indépendantes et obtenir les décisions du responsable produit. Ni tests unitaires, ni entrées provisoires, ni notes de LLM ne s’y substituent.

Conservez les briefs v1, les octets de référence, la grille et la procédure inchangés pour les comparaisons. Ne les modifiez que dans une nouvelle version du corpus, en justifiant la modification et en établissant une nouvelle référence. Ne corrigez pas silencieusement les exemples difficiles. Les sorties restent non déterministes même avec des entrées identiques. Chaque exécution ou répétition a son propre répertoire et identifiant. Ne remplacez pas une tentative et ne retenez pas seulement la meilleure.

### Reproduire une exécution

Prérequis : les outils .NET 10 et PowerShell 7 du dépôt, autorisation explicite des appels payants, accès à un déploiement pédagogique autorisé et deux évaluateurs humains indépendants. L’outil hors ligne ne requiert pas d’identifiants Azure, n’appelle aucun modèle et ne modifie ni valeurs par défaut, ni documents, ni files, ni contrats de l’application.

Depuis la racine du dépôt :

```powershell
# Only creates pending records and extracts the two authorized reference PNGs.
pwsh -NoProfile -File ./scripts/comic-baseline.ps1 -RunDirectory .artifacts/comic-baseline/baseline-001 -Initialize

# After collecting evidence, validates run.json and artifact hashes, then emits JSON.
pwsh -NoProfile -File ./scripts/comic-baseline.ps1 -RunDirectory .artifacts/comic-baseline/baseline-001 > .artifacts/comic-baseline/baseline-001/summary.json

# Credential-free regression checks; these are not live quality measurements.
dotnet test tests/MaiImageGenerator.Tests/MaiImageGenerator.Main.Tests.csproj --filter FullyQualifiedName~ComicBaselineTests
```

1. **Figer la configuration.** Dans `run.json`, consignez le `pipelineRevision` réellement déployé, distinct du `harnessRevision` capturé automatiquement pour la version locale de l’outil. Enregistrez noms de déploiement et versions réelles des modèles de texte et d’image, versions résolues des SDK et paquets, parallélisme d’image, nombre de tentatives, délai de base et révision de la politique de sécurité. Une mise à niveau automatique peut rendre obsolète la version demandée par Bicep. Archivez un instantané assaini par brief comme artefact `configuration`, éventuellement désigné par `sdkVersions`. Les réglages indisponibles restent `null`, avec leur motif dans cet instantané ; `configurationComplete` reste alors faux. N’exportez ni points de terminaison, ni copies de l’environnement, ni jetons, ni chaînes de connexion, ni identités réelles.
2. **Reprendre les entrées exactes.** Exécutez chaque brief une fois, par identifiant, en anglais, avec la réécriture activée et le modèle de mise en page et le nombre de cases attendus. Pour les cas guidés, saisissez `story` tel quel comme description source et archivez la première ébauche sans correction créative. Pour les cas libres, saisissez `story` comme contexte et `panelPrompts` tels quels, sans ébauche. Ajoutez chaque référence comme personnage nommé avec sa description et son PNG fixes, sélectionnez-les dans toutes les cases et laissez inchangées les métadonnées du projet jusqu’à la fin. Archivez le contexte, le style, les prompts, les sélections et la mise en page soumis et approuvés comme preuves `approved-input`, y compris tout réglage autre que la valeur par défaut. Si l’ébauche ne respecte pas le brief, conservez-la et annotez-la plutôt que de la corriger silencieusement.
3. **Conserver chaque résultat.** Utilisez un projet ou une planche distincte, limitée au propriétaire, par brief. Archivez le premier résultat, y compris les échecs, rejets de sécurité et planches partielles. Les tentatives normales du worker et du SDK appartiennent à cette exécution ; une nouvelle soumission utilisateur devient une autre exécution versionnée, pas un remplacement. Conservez la réponse d’ébauche, la réponse authentifiée finale de génération, les prompts d’origine et effectifs, les états et erreurs, et tous les PNG de cases source et de planche disponibles. Lisez via l’API du propriétaire connecté, jamais par export non partitionné ou en rendant les blobs publics.
4. **Renseigner le rapport.** Le [contrat d’exécution](../evaluations/comic-baseline/v1/run.schema.json) définit les champs initialisés. `technicalOutcome` vaut `succeeded` uniquement si toutes les cases attendues et la planche composée sont disponibles et valides. Une planche `Completed` avec un emplacement réservé est `partial`, pas une réussite. Utilisez `failed`, `safety-rejected` et `canceled` pour les états terminaux correspondants et conservez un `errorCategory` assaini. Ne contournez pas la sécurité et ne modifiez pas le brief pour réussir. Documentez les artefacts manquants, erreurs et lacunes de collecte dans les annotations.
5. **Établir le manifeste.** Placez les fichiers sous le répertoire d’exécution, de préférence sous `<brief-id>/…`. Ajoutez les entrées `artifacts` avec `kind`, un `path` relatif avec des barres obliques et l’empreinte SHA-256 en minuscules obtenue avec `(Get-FileHash -LiteralPath <file> -Algorithm SHA256).Hash.ToLowerInvariant()`. N’utilisez ni URL publique, ni chemin absolu, ni remontée de répertoire, ni lien symbolique. L’outil vérifie les empreintes sans télécharger. Il exige l’entrée approuvée, la réponse de génération, la configuration et, pour les planches réussies, tous les PNG de cases et de planche. Les annotations humaines brutes, la sortie de revue et la télémétrie ont leurs propres types.
6. **Noter indépendamment.** Avant de voir une critique générée, deux personnes examinent la planche à la même résolution native avec le brief, les références et les exceptions. Chaque entrée `ratings` comprend un pseudonyme `evaluator`, quatre `scores` entiers et des éléments `evidence` par dimension citant les cases. Exemple de continuité : « Case 3 : le colis change de couleur après avoir été remis. » Une dimension impossible à évaluer vaut `null` avec une explication, jamais 0 ni une note neutre inventée. Annotez aussi les cas échoués ou impossibles à examiner pour expliquer les notes absentes. Conservez les deux notes brutes, leurs écarts et l’arbitrage dans un artefact `annotations`, sans les réduire à un consensus.
7. **Valider, figer et approuver.** Générez le résumé et vérifiez les identifiants en attente, les lacunes de configuration, la couverture des mesures et les vingt rapports. `pendingEvidenceBriefIds` vérifie la présence de preuves de base, pas leur exactitude ni l’autorisation d’une mise en production. Vérifiez manuellement quantités et contenus distincts des images, provenance humaine, tous les résultats et qualité des annotations. Figez le répertoire final, son manifeste, son résumé, la fenêtre UTC de collecte, la version du protocole (révision de ce dépôt) et l’approbation dans le stockage privé. Mettez à jour le registre uniquement avec des identifiants de version approuvés et non sensibles et des états réels. Ne commitez ni sorties générées ni notes.

### Mesures par étape et valeurs inconnues

Renseignez `scaffold`, `rewrite`, `image` et `composition` séparément pour chaque rapport :

| Champ | Mesure et interprétation |
| --- | --- |
| `traces` | Copiez les `scaffoldTraces` et les `traces` des cases, regroupées par `project-scaffold`, `prompt-rewrite` et `panel-image`. Préservez les compteurs indépendamment nullables et `usageSource` ; ne recopiez pas deux fois les traces d’ébauche du projet et de la planche. La composition n’a pas de trace de modèle. Conservez les métadonnées autorisées, pas les réponses du fournisseur. |
| `requestCount` | Comptez les tentatives réelles d’appels aux modèles, y compris les nouvelles tentatives de l’application, du SDK, du transport et les nouvelles livraisons. Dans `measurementEvidence`, joignez une télémétrie non échantillonnée et isolée pour l’exécution ou une autre source vérifiée. Lectures API, interrogation, notifications et composition locale ne comptent pas. La longueur des traces ne mesure que `capturedInvocationCount`, pas le total des requêtes sortantes. Laissez le compte `null` si des tentatives masquées ou lacunes persistent. |
| `retryCount` | Comptez les tentatives supplémentaires vérifiées après chaque demande logique initiale, y compris celles dues aux nouvelles livraisons, en citant la source. Pour plusieurs cases, ne soustrayez pas simplement un au nombre de requêtes. Le coordinateur d’images expose des métriques de tentatives, mais ses agrégats partagés ou échantillonnés ne prouvent pas le compte exact par exécution. |
| `wallDurationMs` | Mesurez le temps écoulé de l’étape, attentes et traitement compris, avec une horloge monotone ou des spans corrélés non échantillonnés. Mesurez la durée du lot d’images, pas la somme des appels qui se chevauchent. Conservez `durationMs` par invocation dans les traces. Sans preuve distincte, la durée de composition, de bout en bout ou en file reste `null`. Archivez les durées de la soumission à l’état terminal et de la file dans la télémétrie. |
| `state` | Distinguez `not-run`, `not-applicable`, `completed`, `failed`, `canceled` et `unknown`. L’ébauche est délibérément non applicable avec zéro appel en parcours libre, et la composition ne fait aucun appel au modèle. Ni l’un ni l’autre n’implique une durée mesurée nulle. |

Toute mesure non nulle exige `measurementEvidence`. Zéro n’est valable que s’il est observé, déclaré par le fournisseur ou que l’absence d’appel est établie, jamais pour une donnée manquante. Une réponse perdue peut laisser inconnus le résultat et la facturation, pas établir une absence de requête.

Les totaux de requêtes et de nouvelles tentatives ne sont renseignés que si le compte de chaque brief est connu ; sinon le total reste `null` avec sous-total connu et couverture. Les jetons sont additionnés séparément pour chaque champ à partir des seules valeurs `provider-reported`. Un `reportedSubtotal` ne constitue pas un total complet. `completeTotal` reste `null` tant que toutes les requêtes comptées n’ont pas de compteur correspondant pour ce champ. Ne déduisez pas le total en additionnant entrée et sortie ; ne présentez pas d’estimations comme usage déclaré. Conservez les estimations signalées dans les traces brutes.

Les p50 et p95 suivent le **rang le plus proche** (`sorted[ceil(p × n) - 1]`) sur les durées disponibles des étapes exécutées, y compris les échecs. Publiez le nombre de mesures et de rapports avec étape exécutée. Une couverture partielle ne représente pas tout le corpus ; sans mesure, les percentiles sont `null`. Les médianes éditoriales et leur effectif décrivent les notes humaines brutes disponibles ; elles ne sont pas le calcul de comparaison appariée ci-dessous.

Le coût est `null` ou `unavailable` : ni l’application ni l’outil hors ligne n’importent de factures détaillées. Si une facturation autorisée devient disponible, consignez séparément sa devise, sa période, sa méthode d’affectation, ses exclusions et sa source avant d’annoncer un coût. Les jetons, la capacité provisionnée, les compteurs manquants et l’absence de frais connus ne démontrent ni gratuité ni rentabilité.

### Comparaison appariée à l’aveugle pour les versions ultérieures

Il s’agit d’un **critère proposé à calibrer après la référence**, pas d’un résultat établi :

1. Figez la configuration candidate et le plan de comparaison avant de voir les résultats. Produisez un résultat candidat pour **chacun** des briefs. Conservez les sorties de référence, sans les régénérer jusqu’à obtenir une paire favorable. Déclarez à l’avance et rapportez toutes les répétitions. Gardez identiques la mise en page, les références, la réécriture, la résolution d’affichage et les autres variables non étudiées. Documentez les différences inévitables et les facteurs de confusion.
2. Le coordinateur attribue des libellés A/B opaques indépendamment pour chaque brief, avec une graine enregistrée et une présentation gauche/droite équilibrée. Masquez le nom du pipeline, l’heure de génération, l’usage, les noms de fichier et les critiques. Ne révélez ni la correspondance ni la graine avant le verrouillage des réponses.
3. Au moins deux personnes notent indépendamment les deux résultats avec la grille fixe et choisissent A, B, égalité ou aucun, avec des raisons par case. Elles voient le brief et ses exceptions, pas les réponses d’autres évaluateurs ni les constats d’un LLM. Conservez préférences, notes, ordres, raisons des valeurs nulles et désaccords. Une troisième personne arbitre en aveugle les préférences divergentes ; conservez aussi le désaccord.
4. Établissez un résultat par brief par accord ou arbitrage. La cible proposée est **au moins 14 des 20 briefs (≥ 70 %) en faveur du candidat**. Les égalités, absences de préférence, paires non évaluables et candidats échoués ou manquants ne sont pas des victoires et restent au dénominateur. Publiez séparément les réussites techniques, les préférences brutes et arbitrées et les désaccords.
5. Pour chaque dimension, prenez la médiane des deux notes indépendantes par sortie et brief, puis leur médiane globale par pipeline. Aucune dimension ne doit régresser. Publiez aussi les différences appariées médianes et le nombre et l’amplitude des désaccords. Utilisez les mêmes paires évaluables pour les deux pipelines, signalez les notes manquantes et déclarez le critère **non concluant** si une des vingt paires manque d’une dimension évaluable. Ne masquez pas les pertes par une surreprésentation des résultats favorables.
6. Enregistrez la décision humaine de publication et ses limites. Vingt exemples conçus pour l’exercice constituent un corpus formatif, pas une preuve de supériorité générale ni de certitude statistique. Élargissez le corpus et sa représentativité avant de généraliser ; conservez v1 pour la comparaison historique.

### Évaluer les critiques face aux constats humains exploitables

Les revues sont expérimentales. Cette référence n’ajoute ni appel de revue ni correction automatique. Une note du modèle sur lui-même ou d’un autre LLM ne constitue pas une vérité terrain.

- Avant de dévoiler les critiques, deux personnes qualifient indépendamment les constats observables à partir des artefacts et du brief. Consignez dans un JSON `annotations` le `briefId`, un `findingId` stable, les numéros de cases, la dimension et la catégorie, la description, la preuve, le caractère exploitable et une correction concrète et autorisée. Conservez les constats bruts et désaccords et arbitrez le jeu de référence humain. Les exceptions artistiques approuvées et les préférences subjectives ne constituent pas des défauts exploitables.
- Évaluez toute revue proposée sur les entrées et sorties figées, dans un contexte indépendant. Versionnez son modèle, prompt, réglages, critique brute, latence, nombre d’appels et usage déclaré dans `reviewer-output` ou `telemetry`. Cette étape facultative est séparée des quatre étapes de référence ; appliquez les mêmes règles de valeurs inconnues et de couverture.
- Faites correspondre chaque constat atomique de revue à au plus un constat humain exploitable arbitré, pour le même défaut, au même emplacement et avec une correction fondée. C’est la condition d’un vrai positif ; un doublon ne l’augmente pas. Enregistrez le `findingId` de revue, l’identifiant humain associé ou `null`, l’arbitrage et une catégorie de faux positif : `unsupported-observation`, `intentional-exception`, `subjective-preference`, `wrong-location-or-character`, `duplicate` ou `unsafe-or-nonactionable-correction`. Un nouveau défaut valide exige une révision documentée de la référence humaine et un nouveau calcul pour toutes les revues comparées, pas un vrai positif automatique attribué au modèle.
- Publiez les effectifs du corpus et les résultats par brief : **précision = constats exploitables distincts appariés / tous les constats de revue émis** ; **rappel = constats humains exploitables appariés / tous les constats humains exploitables**. Signalez les constats humains non appariés (faux négatifs), toutes les catégories de faux positifs et les désaccords. Sans constat émis la précision est indéfinie, pas 100 %. Sans positif humain le rappel est indéfini. Une revue échouée ou absente n’est pas une critique vide réussie.
- Le seuil initial proposé est une précision **≥ 80 %** sur les vingt briefs, avec rappel et catégories de faux positifs publiés. Une précision indéfinie ou une évaluation incomplète ne passe pas. Après établissement de la référence, calibrez les seuils et consignez la décision. Même avec une bonne précision, un rappel faible doit rester visible. En cas d’échec, la revue reste facultative et la correction automatique désactivée. La précision ne suffit pas à autoriser de nouveaux appels par défaut ni des modifications créatives automatiques.

### Accès aux artefacts, rétention et décisions budgétaires

Seul le corpus synthétique fixe est public. Git ignore les fichiers de travail `.artifacts/`, ce qui ne constitue pas un contrôle d’accès. Utilisez un espace de travail chiffré à accès restreint. Lisez les artefacts de l’application seulement via les routes authentifiées et limitées au propriétaire. Archivez les preuves en privé avec un périmètre propriétaire et une version, par exemple sous son préfixe existant avec l’identifiant d’exécution. N’introduisez ni partage public ni requête inter-propriétaires. L’accès des évaluateurs est accordé explicitement par un coordinateur autorisé, sans jeton partagé dans les rapports.

Conservez les instantanés privés complets jusqu’à la décision de publication, plus **90 jours**, sauf autre durée préalable approuvée et consignée. Inscrivez le pseudonyme du responsable, l’emplacement privé, la liste d’accès, l’échéance et la confirmation de suppression dans l’approbation privée. Retirez les copies de travail après vérification de l’archive. À échéance, le responsable efface exports et annotations et supprime les projets pour nettoyer les artefacts de l’application ; suivez séparément les fichiers annexes d’ébauche liés ou non réclamés. Aucune tâche automatique de rétention d’évaluation n’existe et la suppression du projet n’efface pas les archives téléchargées. Une preuve perdue ou expirée est déclarée indisponible, jamais remplacée par une invention.

Avant d’activer des appels supplémentaires de génération ou de revue par défaut, les responsables produit doivent consigner leur décision et des **plafonds par étape de requêtes par brief et de durée écoulée p95**, mesurés face à cette référence, ainsi que les limites de tentatives, de délai et de budget global. `ceilingApproval` reste `null` sans décision. Ses `stages` doivent couvrir les quatre étapes actuelles et leurs `maxRequestsPerBrief` et `maxP95DurationMs`. De nouvelles étapes nécessitent des plafonds et mesures propres. Le rapport constate la présence d’une approbation sans vérifier son application ni sa validité. L’outil n’active aucune étape. L’absence de facturation mesurée ne justifie ni une estimation de rentabilité ni des appels supplémentaires.
