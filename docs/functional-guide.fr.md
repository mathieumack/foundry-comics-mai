# Guide fonctionnel

Langue : [English](functional-guide.md) | **Français**

## Objectif et périmètre

MAI Comic Studio est une application pédagogique pour découvrir les services Azure et les modèles MAI en créant des BD et des livres illustrés. Ce n’est pas un outil de publication destiné à la production. Utilisez des histoires synthétiques et non sensibles, et uniquement des images de référence que vous êtes autorisé à traiter. Consultez la [FAQ sur l’IA responsable](responsible-ai.fr.md) avant un atelier.

La plupart des libellés de l’interface sont actuellement en français ; la section dépliable d’exécution du harnais utilise l’anglais. Ce guide décrit les actions implémentées.

## Naviguer dans l’atelier

Après un envoi incertain dans le Studio, **Vérifier ce tour sans nouvel appel** lit uniquement le tour enregistré avec cet identifiant client par un GET authentifié. La vérification restaure les événements sauvegardés et l’état en cours, sans ouvrir de flux, appeler un modèle ni démarrer/appliquer une préparation. Une réservation absente est signalée explicitement ; le message original revient dans la zone de saisie sauf si vous avez déjà saisi un nouveau texte. Seule votre action distincte **Envoyer** soumet une nouvelle demande avec un nouvel identifiant. Répéter la vérification ne crée jamais de tour. Un consentement de préparation sauvegardé sans état de tâche associé est affiché comme incertain : actualisez pour retrouver l’étape réservée exacte, pas pour démarrer automatiquement une autre préparation.

Les aperçus synthétiques de rendu facultatifs (`STUDIO_PREVIEW_DIRECTORY`, par exemple `files\studio-preview`) intègrent leurs CSS, images de fond et contenu mobile en iframe. Ils s’ouvrent indépendamment ; ils ne prouvent ni l’authentification ni la génération réelles.

Le Studio est toujours disponible, selon les décisions du propriétaire du 28 décembre 2026. L’[évaluation historique du modèle reste NO-GO](assistant-studio-intent-evaluation.fr.md) ; la disponibilité n’est pas une nouvelle évaluation réussie. Le Studio lit les textes enregistrés et prépare les deux formats ; il propose des modifications bornées de BD et de chapitres, et une génération de BD/livre après confirmation auteur. Il ne peut pas examiner les images. **Atelier classique** et l’espace livre restent disponibles pour l’édition complète. Aucun éditeur n’a été retiré.

Quand la lecture authentifiée des capacités réussit, les liens principaux de création et les cartes de projet ouvrent le Studio pour les BD comme pour les livres. **Créer dans l’atelier classique**, **Atelier classique** sur un projet ou `/new` restent disponibles pour le parcours classique. Un échec de lecture des capacités est signalé et conserve la navigation vers les éditeurs classiques ; un Studio direct indisponible garde le lien vers le projet ou l’assistant classique. Le Studio n’a pas de réglage administrateur de désactivation : il est toujours disponible une fois authentifié, comme décrit dans le [guide de déploiement](deployment.fr.md#activation-du-studio-et-capacités-produit).

`/studio` propose une boîte à idées sans formulaire en étapes. Le titre vient de la première phrase (limité à 80 caractères) ; les mentions explicites de manga ou d’aquarelle sélectionnent ce style, sinon la ligne claire est utilisée. La mise en page initiale reste une page de six cases dans cette phase. Ces choix sont annoncés, pas décidés secrètement par le modèle. **Démarrer et préparer** autorise la préparation textuelle de l’idée originale, pas la génération d’images. Si la navigation ou le rechargement précède la réservation d’un tour, l’idée sauvegardée propose un bouton explicite de préparation ; un tour incertain ne peut être vérifié qu’avec le même identifiant client, jamais renvoyé automatiquement comme une nouvelle demande payante.

`/studio/{projectId}` affiche le texte du storyboard, les badges de photos manquantes et les illustrations disponibles sans attendre les cases en cours ; pour un livre, il montre le rail des chapitres, le texte enregistré du chapitre choisi, ses repères de contexte et son illustration téléchargée par l’API authentifiée. Cliquez sur un personnage, une case ou un chapitre pour ajouter du contexte ; tapez `@` suivi du nom exact d’un personnage, ou choisissez-le dans le contrôle de mention. Huit sélections au maximum sont envoyées. Le panneau comprend des réponses rapides et la dictée. Sur écran étroit, il devient un panneau inférieur réduit/déplié utilisable au clavier. La narration s’ouvre sans lecture automatique ; les exports PNG et EPUB réutilisent les téléchargements authentifiés. **Mes histoires** et **Atelier classique** restent disponibles.

La conversation survit à la navigation et au rechargement dans le document du projet du propriétaire, pas dans le stockage du navigateur. Les cartes de progression suivent le point de contrôle durable ; une préparation terminée est appliquée uniquement avec le consentement déjà sauvegardé. Utilisez **Actualiser la conversation et la préparation** après une coupure du flux ou un échec d’actualisation. Effacer la conversation demande confirmation et n’annule ni la préparation ni son application. Un envoi échoué ou incertain n’est pas automatiquement répété. Seules des vérifications synthétiques de rendu et de cycle de vie sont réalisées ici ; le smoke test réel idée-vers-BD-préparée n’est ni autorisé ni vérifié.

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
| `/` | Atelier créatif authentifié ; la création principale ouvre le Studio après une lecture réussie des capacités. |
| `/projects` | Bibliothèque privée ; les cartes BD et livre privilégient le Studio après une lecture réussie des capacités. |
| `/studio`, `/studio/{projectId}` | Boîte à idées des deux formats, ou assistant et vue de lecture d’une BD/d’un livre sauvegardé. |
| `/new`, `/new?inspire=true` | Assistant classique explicite en trois étapes, dont la boîte à idées classique. |
| `/new/book` | Assistant existant en trois étapes avec Livre sélectionné. |
| `/projects/{projectId}` | Espace BD classique explicite avec les personnages partagés et les versions de planches. |
| `/projects/{projectId}/book` | Espace livre avec un navigateur de chapitres et l’éditeur du chapitre actif. |
| `/boards/new` | Génération de BD libre, sans assistant. |

Connectez-vous avec Microsoft Entra ID avant d’utiliser l’atelier. Les métadonnées des projets, références, cases, planches et illustrations sont accessibles via l’API authentifiée. Il n’existe pas de partage public des artefacts.

Le thème clair ou sombre suit d’abord la préférence du navigateur. Un choix explicite est enregistré localement. Les illustrations de la bibliothèque représentent le format du projet ; ce ne sont pas des couvertures générées par IA.

## Vue d’ensemble fonctionnelle

![Bibliothèque privée, progression des cases de BD et planification des livres suivie d’actions explicites par chapitre](images/functional-workflow.svg)

La [source Excalidraw modifiable](images/functional-workflow.excalidraw) accompagne ce schéma. Les flux ci-dessous distinguent les traitements en arrière-plan des actions qui nécessitent de laisser l’éditeur de livre ouvert.

## Dicter du texte dans les BD et les livres

Lorsque la fonction est activée dans une région Azure et un navigateur compatibles, **Dicter** apparaît à côté de l’idée dans l’assistant partagé (BD ou livre) ; de l’idée, de la promesse narrative, de la fin, de l’action visible et des dialogues du scénario BD ; et du résumé, de l’évolution des personnages, de la continuité, de la prose (**Votre texte, toujours modifiable**) et de la consigne d’illustration d’un chapitre de livre. Les titres, noms de personnages, nombres de chapitres, prompts d’images BD et textes de lettrage n’ont pas de dictée.

Le navigateur doit disposer d’une origine sécurisée, d’AudioWorklet et d’une insertion de texte native annulable. Sinon le contrôle est masqué et la saisie manuelle reste inchangée.

Placez le curseur ou sélectionnez du texte, puis activez **Dicter** à la souris, avec Entrée ou Espace. C’est un bouton à bascule : activez **Arrêter la dictée** pour terminer. Un minuteur et un indicateur textuel signalent l’enregistrement. Une annonce polie avertit à 4:30 et la capture s’arrête automatiquement à cinq minutes. Une seule dictée/transcription est active à la fois. Le microphone est arrêté avant l’envoi.

MAI-Transcribe insère un texte lisible au curseur, remplace uniquement la sélection et rend le focus au même champ. La liaison Blazor/Radzen habituelle reçoit la modification. **Ctrl+Z** retire l’insertion via l’historique d’annulation natif du navigateur ; corrigez les erreurs de reconnaissance avant d’enregistrer. Un `maxlength` existant est respecté, avec un avertissement si la transcription est tronquée (12 000 caractères pour l’idée de l’assistant). Aucune nouvelle limite artificielle n’est ajoutée à la prose d’un chapitre. La dictée ne sauvegarde, ne prépare, n’approuve et ne génère rien : utilisez ensuite les actions distinctes existantes.

Le refus du microphone, son absence/le silence, les quotas et les indisponibilités temporaires produisent des alertes françaises spécifiques ; la saisie reste possible. Après un échec récupérable, choisissez **Réessayer la transcription**, en respectant un éventuel `Retry-After`, ou **Abandonner**. L’audio reste uniquement en mémoire du navigateur, au plus dix minutes, puis disparaît après réussite, abandon, retrait du chapitre/composant ou navigation. La fonction désactivée ou un navigateur incompatible masque le contrôle sans changer la saisie. Consultez la [confidentialité](responsible-ai.fr.md#quelles-données-la-dictée-traite-t-elle) et le [déploiement](deployment.fr.md#dictée-vocale).

## Écouter une planche, une case ou un chapitre de livre

Dans Résultat, **Écouter la planche** lit la planche enregistrée dans l'ordre des cases ; **Écouter la case N** lit seulement la case sélectionnée. La visionneuse plein écran propose les mêmes contrôles. **Mettre en pause**, **Arrêter** et **Vitesse** (0,75×, 1×, 1,25×, 1,5×, 2×) contrôlent la lecture sans nouvelle synthèse. Seule la vitesse est mémorisée dans le stockage du navigateur. Rien ne démarre automatiquement.

**Lire la transcription** expose le texte exact prononcé sans nécessiter d'audio : en-tête de la case, instant représenté et action visible approuvés, puis légendes et dialogues dans l'ordre du lettrage, avec les noms des locuteurs connus. Si le scénario a changé depuis l'approbation de la planche, la description utilise le prompt de case enregistré par l'auteur, jamais un scénario ultérieur ni le prompt effectif d'image enrichi par le système. La case ou le passage courant reçoit un repère textuel et `aria-current` ; les images sont reliées à leur alternative textuelle. Fermer la visionneuse rend le focus et arrête la lecture.

Pour un livre, **Écouter le chapitre** dans **Le récit** lit l'en-tête et la **prose enregistrée** du chapitre choisi, en passages de 4 000 caractères au plus, sans couper de mot. Résumé, continuité, évolution des personnages et consignes d'illustration/prose ne sont pas lus ; les illustrations ne sont pas décrites. Enregistrez d'abord les modifications en attente. Un chapitre vide, non enregistré ou en cours de génération explique pourquoi la lecture est désactivée. Au-delà de 30 000 caractères normalisés, un chapitre ne peut pas être narré.

Les alertes françaises distinguent un contenu modifié (recharger la planche/le chapitre), trop de demandes (patienter), un refus de lecture du navigateur (cliquer à nouveau) et une indisponibilité temporaire. La transcription reste accessible si l'audio est désactivé ou échoue. Changer de chapitre, naviguer, retirer le lecteur ou `pagehide` arrête l'audio et libère les passages/URL d'objet temporaires. Un seul passage est préchargé à l'avance ; une nouvelle lecture réutilise les passages uniquement dans la session courante du navigateur.

La mention visible **Voix de synthèse (MAI Voice), générée par IA** identifie la voix synthétique. MAI-Voice est en préversion publique sans SLA, non recommandé pour la production. Il n'y a ni repli vers une voix du navigateur, ni audio persisté, ni analyse d'image, ni appel supplémentaire pour écrire une narration. Consultez la [confidentialité](responsible-ai.fr.md#quelles-données-la-narration-traite-t-elle) et le [déploiement](deployment.fr.md#narration-vocale).

## Créer une BD

1. Commencez une nouvelle histoire, saisissez l’idée et choisissez le format BD.
2. Choisissez [**Tout préparer avec MAI**](#tout-préparer-avec-mai) pour préparer en arrière-plan le scénario, la distribution et un premier storyboard, ou **Ouvrir mon scénario** pour écrire manuellement sans appel de modèle. Le contexte de l’assistant reste la direction artistique (style et notes visuelles facultatives), pas une ancienne ébauche de prompts.
3. Dans **Histoire**, écrivez et enregistrez le scénario indépendamment des images, ou [préparez une proposition en arrière-plan](#préparer-ma-bd-en-arrière-plan). Dans **Personnages**, ajoutez des personnages nommés au projet et, si vous le souhaitez, téléversez des références PNG ou JPEG.
4. Pour une planche guidée, passez à **Storyboard** pour [préparer le brouillon de mise en page](#préparer-un-brouillon-de-storyboard) à partir du scénario sauvegardé, puis approuvez et illustrez explicitement cette révision.
5. Pour travailler en mode libre, ouvrez **Planche à illustrer**, choisissez une mise en page, modifiez ou réordonnez les prompts et sélectionnez les personnages. Une autre mise en page reconstruit les emplacements. Ni le scénario ni le storyboard éditorial ne modifient ces prompts automatiquement.
6. En mode libre, choisissez d’activer ou non la réécriture des prompts, puis sélectionnez **Illustrer en mode libre**. La soumission libre ne nécessite ni scénario ni approbation.
7. Dans **Planche à illustrer**, suivez la progression de chaque case. L’illustration sélectionnée et les miniatures s’actualisent à mesure que les images arrivent, sans attendre la composition. Vous gardez le choix de la case sélectionnée.
8. Consultez les prompts effectifs et les erreurs par case. **Résultat** affiche le PNG assemblé après composition ; téléchargez les PNG de cases disponibles et la planche.

Les références guident l’identité visuelle sans garantir la cohérence. Avant la mise en file, les nouvelles soumissions figent les prompts relus, le contexte, la mise en page, les noms et descriptions des personnages sélectionnés, les octets de référence et les paramètres de génération. Modifier un personnage ou remplacer ou supprimer une référence n’affecte que les futures soumissions. Les versions enregistrées affichent les sélections acceptées. Les anciennes versions sans instantané continuent à lire les métadonnées courantes et ne prétendent pas disposer d’entrées figées.

Les exécutions acceptées conservent leurs copies privées des références jusqu’à la suppression définitive du projet. Supprimer le personnage ou la référence source n’efface pas ces copies. Les détails de génération fournissent les identifiants d’exécution et de tentative, les versions du déploiement et du modèle de mise en page, les paramètres et les empreintes des références, sans exposer de chemins de blobs privés. Une version réelle de modèle inconnue reste inconnue. Des entrées reproductibles ne garantissent pas des résultats identiques : les modèles peuvent évoluer et leurs sorties ne sont pas déterministes.

### Tout préparer avec MAI

À la dernière étape de l’assistant BD, **Tout préparer avec MAI** crée le projet et lance une préparation `Kickoff` durable et uniquement textuelle sur la file de préparation existante. Vous pouvez quitter puis rouvrir le projet : la même étape est retrouvée, avec une actualisation automatique tant qu’elle est en cours et **Actualiser l’état** au besoin. Aucune photo n’est envoyée à la préparation. Celle-ci demande une proposition au créateur et au plus une réparation de format, sans variantes ni relecture facultative. Les appels textuels peuvent être facturés ; **aucune image n’est demandée avant l’action finale d’illustration**.

Pour cette action, l’idée est limitée à 10 000 unités de code UTF-16 et l’entrée de préparation encodée à 32 768 octets. L’assistant affiche la taille encodée courante : l’idée est comptée deux fois avec le brief et le contexte visuel, et certaines écritures occupent plus d’octets. Raccourcissez l’idée ou les notes visuelles si le budget est dépassé. Ces limites ne modifient ni la planification des livres ni la création manuelle de BD.

Le worker prépare des personnages nommés et une proposition de scénario. À la fin de l’étape, en l’absence de modifications locales non enregistrées ou d’opérations incompatibles, l’atelier demande automatiquement à l’API de l’appliquer atomiquement : nouveaux personnages, scénario en révision 1 et storyboard **non approuvé** en révision 1. Cela ne réussit que si aucun scénario ni storyboard n’a été enregistré et si le contexte enregistré et l’ensemble complet des identifiants/noms des personnages existants correspondent encore. Aucun ajout partiel de personnages ne subsiste en cas d’échec. Le storyboard initial suit le modèle de l’assistant et le sens de lecture enregistré, comprend le cadrage et des zones de texte provisoires uniquement en présence de dialogue, et ne crée ni bible visuelle ni faits de continuité. C’est un point de départ modifiable, pas un récit dont la qualité aurait été approuvée.

Avant qu’une planche existe, une carte **au-dessus des onglets de l’atelier** affiche la préparation, puis **Votre BD est prête à être illustrée**. Depuis cette carte :

1. Choisissez **Relire le scénario** ou **Ajuster le storyboard** pour inspecter les textes et la disposition enregistrés.
2. Modifiez les noms des personnages puis choisissez **Enregistrer le nom**. Chaque personnage indique les cases où il apparaît ou parle.
3. Téléversez facultativement des références PNG/JPEG via le contrôle existant (jusqu’à quatre fichiers par envoi, 10 Mio par image). Ces photos servent uniquement de références à l’illustration ultérieure, pas à la préparation textuelle.
4. Choisissez **Illustrer la planche**. Cette action approuve explicitement les révisions affichées du scénario/storyboard, puis soumet le parcours d’illustration guidée existant. L’absence de photos n’est pas bloquante : une confirmation intégrée nomme les personnages concernés et prévient que leur apparence peut varier ; choisissez **Illustrer quand même** ou ajoutez d’abord des photos. Sans photo manquante, un clic effectue l’approbation et la soumission ; l’approbation elle-même n’appelle aucun modèle.

Les noms ou modifications d’éditeur non enregistrés, les opérations en cours et les révisions obsolètes désactivent l’illustration avec des raisons visibles. Enregistrez ou écartez vos modifications, assurez-vous que le storyboard correspond au scénario enregistré et choisissez **Recharger les révisions** si demandé. Une soumission non confirmée exige de vérifier les planches existantes avant une nouvelle approbation/soumission. Dès qu’une planche existe, la carte disparaît et la planche soumise s’ouvre dans l’onglet **Résultat** existant, avec la progression, les alertes de complétude et les téléchargements habituels ; cette expérience de résultat ne change pas.

Les préparations en échec, refusées, expirées, inconnues ou obsolètes conservent les personnages, le scénario et le storyboard du projet. Un envoi non confirmé ou retardé permet de renvoyer explicitement la **même** étape admissible ; ce n’est pas une nouvelle tentative textuelle. **Réessayer** après une étape terminale non appliquée peut lancer une **nouvelle étape bornée** uniquement si aucun scénario ni storyboard n’est enregistré (révision 0). Une tentative `Unknown` peut déjà avoir été facturée ; réessayer peut occasionner d’autres appels textuels. Une application terminée est mémorisée et n’est pas rejouée sur des modifications ultérieures. Si des modifications non enregistrées empêchent l’application, conservez-les ou écartez-les délibérément avant **Appliquer la préparation** ; le travail enregistré n’est jamais écrasé. Consultez le [contrat du créateur](comic-script-creator.fr.md#préparation-kickoff-de-lassistant) et les [limites de reprise et de budget](architecture.fr.md#préparation-de-bd-en-arrière-plan).

Le créateur manuel, le storyboard manuel, l’éditeur libre et l’ancien parcours d’ébauche de prompts restent distincts et disponibles ; Kickoff ne synchronise pas leurs prompts et ne demande aucune relecture automatique.

### Enregistrer un scénario modifiable

Le brief propose un public général, un ton d’aventure, le nombre de cases choisi (six par défaut) et une lecture de gauche à droite. Définissez la promesse narrative et la fin. Pour chaque scène, décrivez l’objectif du personnage, l’obstacle et ce qui change. Pour chaque case, décrivez un instant unique, l’action visible et ce que le lecteur doit comprendre. Le cadrage, les positions des personnages, la continuité, les transitions et les notes visuelles séparées sont facultatifs. Ajoutez le dialogue sous forme de répliques ordonnées et choisissez les locuteurs parmi les personnages du projet. Un dialogue non renseigné est distinct d’une case déclarée muette.

Enregistrez le scénario dans **Histoire**. En rouvrant le projet, vous retrouvez sa dernière révision enregistrée. Chaque scène doit contenir au moins une case et le total doit correspondre au format : strip de trois cases, planche dynamique de cinq cases, planche de six cases ou format personnalisé d’une à huit cases. Déplacez les cases au sein d’une scène ou d’une scène à l’autre sans perdre leurs dialogues ni leurs liens avec les personnages. Un enregistrement fondé sur une révision obsolète est refusé ; rechargez pour abandonner vos modifications non enregistrées et voir la dernière version. Pour supprimer un personnage utilisé dans le scénario, retirez d’abord ses apparitions et ses répliques, puis enregistrez.

Les anciennes planches composées uniquement de prompts s’ouvrent comme auparavant. Si le projet n’a pas encore de scénario enregistré, ouvrez une de ses planches et choisissez **Histoire → Adapter cette planche**. L’adaptation copie les prompts enregistrés dans des notes visuelles distinctes et reprend les identifiants de personnages disponibles. Les positions, faits narratifs et dialogues manquants restent non renseignés. La planche n’est pas modifiée. `/boards/new` reste disponible pour la génération libre à partir de prompts.

### Préparer ma BD en arrière-plan

Cette action manuelle de l’étape Creator est distincte de [Kickoff](#tout-préparer-avec-mai) dans l’assistant. Dans **Histoire**, choisissez **Préparer ma BD** pour demander une proposition textuelle à partir du brief et des personnages sélectionnés dans le projet. Si aucun brouillon n’existe, l’idée et le format initiaux du projet sont utilisés. Pour modifier le brief ou saisir une idée manquante, ouvrez d’abord l’éditeur de scénario.

Vous pouvez quitter l’atelier et revenir dans **Histoire** : la même préparation, en cours ou terminée, est retrouvée sans nouvelle demande. La progression s’actualise automatiquement tant que la page reste ouverte sur **Histoire** ; au besoin, choisissez **Actualiser la préparation**. Si l’envoi n’est pas confirmé ou tarde et qu’une nouvelle tentative est disponible, **Réessayer l’envoi de cette préparation** ne remet en file que la même étape. Les échecs, expirations, résultats inconnus et étapes obsolètes sont signalés explicitement. Une étape terminée ne redémarre pas sur cette révision ; continuez à écrire ou enregistrez une révision plus récente avant de préparer à nouveau.

Ouvrez la proposition préparée et choisissez explicitement de remplacer le brouillon affiché. Les modifications non enregistrées exigent une confirmation supplémentaire ; une révision enregistrée plus récente rend les anciens résultats inapplicables. Enregistrez vous-même le scénario, puis choisissez **Continuer vers le storyboard**. Vous pouvez vous arrêter au storyboard, qui n’appelle aucun modèle : la préparation ne demande aucune relecture facultative, n’approuve pas le storyboard et ne génère pas d’images.

### Demander des propositions de scénario

Dans l’éditeur de scénario, saisissez l’idée, le format et la longueur, le public, le ton et le sens de lecture, puis sélectionnez les personnages du projet à inclure. **Proposer un scénario** demande une proposition structurée avec promesse narrative, fin, scènes, cases et dialogues. **Demander deux variantes** demande explicitement deux alternatives à la première proposition. Cela utilise le modèle textuel, pas la génération d’images ni l’ancienne ébauche de prompts.

Inspectez la proposition avant de choisir **Remplacer le brouillon par cette proposition**. Cette action ne remplace que le brouillon affiché ; enregistrez explicitement pour remplacer le scénario sauvegardé. Aucune proposition n’écrase silencieusement votre travail, ne soumet de planche ni ne modifie les prompts du storyboard. Une sortie invalide donne lieu au plus à une demande de réparation de format ; un refus ou un échec persistant laisse le brouillon existant disponible. Une révision obsolète exige un rechargement. Ces appels au premier plan sont hors du budget d’exécution de planche et de son registre d’exécution ; ils ne prouvent pas une qualité narrative calibrée.

Consultez le [créateur et réviseur de scénarios](comic-script-creator.fr.md) pour les contrats de requête, la durée de vie des aperçus et la procédure distincte d’évaluation hors ligne du réviseur.

### Demander des conseils éditoriaux facultatifs

Enregistrez votre scénario, ouvrez **Relecture éditoriale facultative**, puis choisissez **Demander l’avis de l’IA**. Vous pouvez décrire vos choix créatifs intentionnels en 800 caractères maximum. La relecture est un appel explicite au modèle textuel, au premier plan, sur la révision enregistrée et dans un contexte distinct ; ce n’est ni une condition automatique avant illustration ni une inspection des images.

Au plus huit constats localisés peuvent porter sur des cases redondantes, des scènes sans évolution, une action manquante, une révélation prématurée, un dialogue explicatif ou un ordre de lecture ambigu. Chacun fournit une justification, une modification locale facultative, une gravité et une confiance indicative. La confiance est un jugement de modèle non calibré, pas une probabilité mesurée. Le silence, la répétition, l’ambiguïté, les flashbacks et les informations retardées intentionnels ne sont pas automatiquement des défauts ; les champs non renseignés restent inconnus.

Accepter ou refuser un conseil enregistre votre décision sans appliquer de modification, approuver l’histoire ni générer d’images. Effectuez vous-même les changements souhaités et enregistrez. L’absence de constats ne certifie pas la qualité ; une relecture indisponible ou en échec n’est pas une relecture vide réussie. Vous pouvez continuer sans conseil. Une relecture enregistrée est réutilisée pour les mêmes révision et notes d’exception ; des notes différentes ou des révisions de scénario/relecture périmées peuvent provoquer un conflit. Le projet conserve au plus 20 relectures ; atteindre cette limite ne bloque ni l’édition ni la génération. Cet historique de conseils est distinct de la sélection explicite des candidats de case du harnais et reste hors du budget/registre de planche. Aucune correction automatique ni approbation autonome de qualité n’est implémentée.

### Effectuer des modifications éditoriales ciblées

Enregistrez le scénario, puis ouvrez **Actions éditoriales ciblées** dans Histoire. Sélectionnez une scène et, au besoin, une case. **Rendre cette scène plus visuelle** propose uniquement de modifier la description visuelle active des cases de cette scène (consigne visuelle, action visible ou instant représenté, dans cet ordre). **Raccourcir les dialogues de cette case** conserve les personnages qui parlent et l’ordre des répliques existantes. **Renforcer la fin** n’est disponible que sur la dernière case : l’action peut modifier le résumé de la fin du scénario et la description visuelle de cette case. Aucune action n’ajoute, ne déplace ni ne supprime de cases. Chaque proposition est une requête textuelle facultative et distincte, pas une évaluation de la qualité d’écriture.

Examinez la justification, les valeurs avant/après, l’incidence sur l’approbation du storyboard et les planches et cases désignées avant de choisir **Appliquer au scénario enregistré**. Une nouvelle révision rend obsolète l’approbation de la révision précédente. La liste compare les entrées visuelles d’origine acceptées sur les 25 planches les plus récentes au maximum, lorsque la révision source et la correspondance des cases sont connues. Les images des anciennes planches, des planches libres ou d’autres révisions sans preuve suffisante sont signalées comme inconnues. Une modification de l’entrée visuelle ne constitue pas un jugement sur l’image sélectionnée. Modifier uniquement un dialogue ou le résumé de la fin ne change pas les entrées visuelles. Appliquer ou rejeter ne régénère aucune image et ne modifie ni les entrées acceptées, ni les images sélectionnées, ni le lettrage.

**Annuler la dernière action éditoriale** rétablit le texte antérieur dans une nouvelle révision, même après réouverture du projet, tant qu’aucun autre enregistrement du scénario n’a pris le relais. Une ancienne approbation n’est pas réactivée. Si un autre enregistrement ou un changement d’incidence rend la proposition obsolète, l’éditeur signale le conflit sans remplacer le texte affiché ; rechargez le scénario enregistré ou actualisez l’aperçu selon le cas. Le rejet d’une proposition est local et n’enregistre rien.

**Vérifier la continuité de cette scène** réutilise les [règles de continuité](#renseigner-la-continuité-des-cases) déterministes et les exceptions enregistrées pour la scène et la révision. La commande n’utilise aucun modèle et ne modifie ni les approbations, ni les faits, ni les exceptions. Des faits manquants ou obsolètes ne démontrent pas l’absence de problème ; utilisez l’éditeur de continuité pour les mettre à jour.

### Préparer un brouillon de storyboard

Enregistrez le scénario, puis ouvrez **Storyboard → Brouillon du storyboard**. L’aperçu montre les tailles relatives des cases et numérote les emplacements de haut en bas, dans le sens de lecture sauvegardé, de gauche à droite ou de droite à gauche dans chaque rangée. Sélectionnez une case pour lire son dialogue, l’avancer ou la reculer dans l’ordre de lecture, noter son cadrage ou marquer un rectangle provisoire réservé au texte. Les dialogues, le cadrage du scénario et le sens de lecture se modifient toujours dans **Histoire**. Les rectangles réservés au texte ne produisent pas de lettrage.

Quand vous changez de modèle, relisez la correspondance proposée avant de l’appliquer. Les cases conservent leur ordre relatif de lecture ; les petits modèles peuvent laisser des cases non placées. L’éditeur indique les cases qui seront retirées et demande une confirmation explicite. Annulez pour conserver le brouillon sans changement. Les retraits confirmés ne touchent que le storyboard, pas le scénario ; vous pourrez placer les cases du scénario dans les emplacements libres. Pour les scénarios de sept ou huit cases, le modèle classique du brouillon utilise la disposition existante à deux colonnes. Enregistrez explicitement pour sauvegarder le brouillon.

Le storyboard affiche sa propre révision et celle du scénario sauvegardé qu’il utilise. Si le scénario change, relisez la correspondance proposée avec la nouvelle révision avant de sauvegarder de nouveau. Les cases dont l’identifiant est conservé gardent leurs notes et leurs zones de texte provisoires. Un enregistrement obsolète n’écrase jamais un brouillon plus récent ; rechargez pour ouvrir la version enregistrée. Préparer, prévisualiser, modifier et enregistrer le storyboard ne contacte aucun modèle, ne met rien en file et n’approuve aucun travail.

Choisissez **Proposer des variantes de rythme** pour comparer les pistes Rapide, Suspense et Émotion. Ces propositions fondées sur des règles reprennent l’ordre du storyboard enregistré s’il correspond à la révision du scénario, ou celui du scénario enregistré sinon. Sélectionnez une option pour voir son nombre de cases, ses suggestions de cadrage, de temps muet et de placement de la révélation, puis comparez l’ordre d’origine à la disposition proposée dans votre sens de lecture. Les cases sans correspondance sont listées explicitement, y compris celles déjà non placées. Les suggestions ne déterminent pas les temps forts indispensables et ne modifient pas les dialogues.

Pour enregistrer une variante, sauvegardez d’abord vos modifications du scénario et du storyboard. Utilisez les sélecteurs pour placer une case du scénario sans correspondance dans un emplacement vide ou remplacer une case proposée. Vérifiez le nouvel ordre de lecture, puis confirmez exactement les cases encore sans destination, y compris celles délogées par une nouvelle correspondance. Leurs emplacements, notes de cadrage et zones de texte sont retirés du storyboard uniquement ; le scénario, dialogues compris, reste intact. Choisissez ensuite **Appliquer cette variante de rythme**. Si un autre enregistrement rend l’aperçu obsolète, rechargez le storyboard enregistré et redemandez des variantes. **Écarter les variantes** n’enregistre rien.

**Annuler la dernière variante de rythme** rétablit le storyboard précédemment enregistré (ou son absence) tant que les révisions appliquées du scénario et du storyboard sont toujours d’actualité. L’application et l’annulation avancent les révisions enregistrées sans rétablir ni accorder d’approbation. Pour envoyer ensuite une planche guidée, approuvez d’abord le nouveau storyboard. Prévisualiser, appliquer ou annuler une variante ne modifie ni les entrées de planche acceptées, ni les images sélectionnées, ni le calque de lettrage distinct, n’appelle aucun modèle et ne met aucun travail en file.

Choisissez **Approuver cette révision** pour approuver le scénario sauvegardé, la correspondance des cases et la mise en page. Les décisions sur les constats éditoriaux ne valent pas approbation. Après avoir sauvegardé des modifications au scénario ou au storyboard, vous devez approuver de nouveau la paire de révisions courante. L’approbation n’appelle aucun modèle. **Illustrer le storyboard approuvé** est une action distincte qui ne met en file que les cases placées, en respectant le sens de lecture et en laissant les emplacements libres vides. Chaque case placée nécessite une consigne visuelle, une action visible ou un instant représenté sauvegardé (dans cet ordre de priorité). L’API ajoute le cadrage du scénario et les notes de cadrage du storyboard, et utilise les personnages sélectionnés dans le scénario. Elle ne réécrit pas les prompts et n’utilise ni les dialogues structurés ni le contexte du mode libre. Dans la limite de taille du prompt, elle demande une illustration sans texte et une zone peu chargée dans le rectangle prévu pour le texte, s’il existe. Le modèle d’image peut tout de même ajouter du texte indésirable ou ignorer la zone.

La section d’illustration guidée liste les emplacements placés sans description visuelle et désactive la soumission jusqu’à leur correction. Ouvrez le scénario, renseignez l’un de ces champs pour chaque case indiquée et enregistrez-le ; mettez à jour et enregistrez le storyboard pour la nouvelle révision du scénario, puis approuvez-le à nouveau.

Une approbation autorise un seul envoi. Si la demande est obsolète ou déjà utilisée, rechargez le storyboard. Si une copie ou une mise en file a échoué ou que la réponse s’est perdue, vérifiez les planches du projet avant d’approuver explicitement un autre envoi. Ouvrez la planche enregistrée pour suivre les images et voir les révisions d’origine ; les modifications ultérieures ne changent ni sa mise en page ni ses entrées acceptées.

### Renseigner la continuité des cases

Ouvrez **Storyboard → Continuité** après avoir enregistré le scénario. Choisissez une case du scénario, même si elle n’est pas placée dans le storyboard. Pour **Avant la case** et **Après la case**, renseignez uniquement les faits connus : lieu, moment, personnages visibles, positions à gauche ou à droite à l’écran, regards, déplacements, tenues et accessoires tenus. Les personnages proviennent du projet ; les lieux et accessoires proviennent de la bible visuelle enregistrée. Aucun champ n’est prérempli à partir du texte ou des repères de référence. Laissez un inventaire inconnu non renseigné ; cocher **Renseigner les accessoires tenus** sans sélectionner d’accessoire indique explicitement que le personnage n’en tient aucun.

Enregistrez pour comparer les faits **après** la case aux faits **avant** la case suivante dans la même scène. Les alertes nomment les deux cases et signalent la disparition explicite d’un accessoire, un changement de tenue ou une inversion du déplacement ; des faits manquants ne constituent pas une contradiction. Pour un croisement volontaire, une ellipse temporelle ou une autre transition intentionnelle, expliquez cette alerte et enregistrez l’exception. L’alerte reste visible avec votre explication, que vous pouvez modifier ou retirer.

La réouverture affiche les faits enregistrés et les explications actuelles. Toute modification des faits enregistrés invalide les exceptions précédentes. Si le scénario ou la bible avance, les anciennes alertes et explications ne s’appliquent plus : vérifiez les faits conservés pour les identifiants encore présents, puis enregistrez de nouveau. Si un autre enregistrement l’emporte, rechargez la version enregistrée avant de réessayer.

Une nouvelle soumission guidée fige les faits enregistrés applicables à chaque case placée. Si ces faits sont obsolètes, vérifiez-les puis enregistrez-les avec le scénario et la bible actuels avant de soumettre à nouveau. Les faits des cases omises, les alertes et les explications ne sont pas transmis au modèle d’image. Enregistrer la continuité ne modifie ni le scénario ni l’approbation, ne lance aucune illustration et ne change aucune exécution antérieure ; les nouvelles tentatives continuent d’utiliser les faits acceptés. La soumission reste possible sans continuité et les planches libres ne l’utilisent pas.

### Enregistrer et utiliser une bible visuelle

Ouvrez **Histoire → Bible visuelle**. Ajoutez les personnages du projet avec leur apparence de référence, leurs signes distinctifs, leur tenue et leurs expressions. Ajoutez des lieux, accessoires, palettes ou styles nommés, avec leurs propres contraintes visuelles. Vous pouvez lier jusqu’à quatre images déjà associées aux personnages de ce projet par entrée ; le téléversement se fait dans **Personnages**. Une bible contient jusqu’à 32 entrées. L’enregistrement et la réouverture n’appellent aucun modèle. Chaque entrée garde son identifiant et change de version si ses notes ou ses liens d’images changent. En cas de conflit, rechargez la bible enregistrée avant d’appliquer de nouveau vos modifications.

Après l’approbation du storyboard, cliquez sur **Choisir des repères de la bible**. Dépliez chaque case concernée, cochez jusqu’à quatre entrées, puis choisissez **Illustrer avec les repères sélectionnés**. Les entrées de personnages ne sont proposées que dans les cases où le personnage apparaît dans le scénario enregistré. Chaque case peut utiliser au plus 16 images distinctes, références de personnages existantes comprises. La planche acceptée affiche les versions d’entrées retenues et réutilise leurs textes et octets d’image exacts pour les tentatives ultérieures, y compris les révisions de consigne. Les entrées non cochées n’ajoutent aucun repère ; ne rien cocher ou illustrer en mode libre conserve le comportement existant.

Si la bible a changé, rechargez le storyboard et actualisez les repères avant de vérifier et refaire la sélection. Une image manquante, dissociée ou remplacée doit être corrigée avant la mise en file ; revenez à la bible pour retirer ou mettre à jour son lien. Modifier la bible ne régénère aucune illustration et ne change pas la version de case sélectionnée. Les repères ne garantissent pas la cohérence du modèle.

Sur une planche enregistrée dans un projet, ouvrez **Résultat → Aller plus loin → Impact de la bible visuelle**, puis cliquez sur **Vérifier les cases**. Le rapport compare uniquement les entrées et les images liées retenues pour cette planche, à partir de la dernière bible enregistrée et non des modifications non sauvegardées. Il indique les cases affectées, affiche les versions d’entrée retenues et actuelles quand elles sont disponibles, et permet de consulter les empreintes retenue et observée d’une image modifiée. Une modification sans rapport ne signale pas d’autres cases. Les instantanés anciens ou incomplets affichent **inconnu**, et non « inchangé ». Relancez la vérification après un enregistrement pour obtenir une nouvelle comparaison. La vérification ne change ni les approbations, ni les instantanés, ni les illustrations sélectionnées, et ne déclenche aucune génération. Les nouvelles tentatives et les révisions de consigne d’une case réutilisent toujours leurs repères initiaux ; pour utiliser les repères actualisés, soumettez explicitement une nouvelle planche guidée avec une nouvelle approbation.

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
    Wizard[Tout préparer avec MAI] --> PrepQueue[File textuelle existante - Kickoff]
    PrepQueue --> Proposal[Le worker enregistre la distribution et une proposition de scénario]
    Proposal --> Apply[Atelier sans modifications locales - demande d’application atomique]
    Apply --> Ready[Distribution, scénario et storyboard non approuvé enregistrés - aucune image]
    Ready --> Review[Relire, modifier et enregistrer textes, disposition et photos facultatives]
    Review --> Final[Illustrer la planche - confirmer les noms sans photo si nécessaire]
    Final --> Approve[Approuver les révisions affichées et soumettre la planche guidée]
    Approve --> Validate
    Idea[Décrire et relire le récit] --> Edit[Modifier la mise en page, les cases et les personnages]
    Edit --> Submit[Soumettre une version de planche libre]
    Submit --> Validate{Entrées valides pour l’API ?}
    Validate -->|Non| Correct[Afficher l’erreur et corriger]
    Correct --> Edit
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
    Save --> Notify[Notifier l’atelier du propriétaire]
    Placeholder --> Notify
    Notify --> Scenes[Actualiser l’état et afficher chaque image et miniature disponible]
    Scenes -.-> Poll[Actualiser toutes les 5 secondes pendant le traitement, même sans notification]
    Notify --> Settled{Toutes les tâches de case sont terminées ?}
    Settled -->|Non| Other[Les autres cases continuent]
    Settled -->|Oui| Compose[Composer et enregistrer le PNG de la planche]
    Compose --> Completed[Passer à Completed et récupérer les artefacts via l’API]
    Poll -.-> Scenes
    Worker -->|Échec non géré de la tâche ou de la persistance| Failed[Enregistrer l’échec et permettre une nouvelle livraison]
```

Le traitement et la complétude du résultat sont distincts. Les états `Pending`, `Processing`, `Completed`, `Failed` et `Canceled` conservent leur sens : une planche `Completed` peut contenir des cases `Failed`, remplacées par des emplacements réservés. La fin du traitement ne signifie pas que chaque scène a produit une image. Un échec isolé n’annule pas les autres cases. Le [harnais créatif](creative-harness.fr.md) distinct enregistre les limites d’exécution, la revue des candidats et l’intervention sans changer ces états de traitement.

L’onglet **Résultat** commence par une bande d’état compacte, suivie uniquement si nécessaire des alertes destinées à l’auteur, puis de la planche composée ou de l’avancement de la génération. Une planche partielle de six cases avec quatre images et deux échecs porte le libellé **Planche incomplète** et le détail **4 cases illustrées · 2 en échec** ; les emplacements sans image restent dans le PNG composé. La complétude décrit la disponibilité des artefacts, pas leur qualité ni leur approbation éditoriale. La sélection explicite d’un candidat de case est suivie séparément ; l’approbation éditoriale de toute l’histoire n’est pas implémentée. Pour les planches de projet, le lettrage, l’impact de la bible visuelle et les détails opérateur sont regroupés dans des sections repliées sous **Aller plus loin**. Ces diagnostics ne sont pas affichés dans les autres onglets.

- **Attente en file :** l’API a enregistré l’état `Pending`, le traitement n’a pas démarré.
- **Limitation du fournisseur :** le diagnostic de la case signale la limite de requêtes et l’attente automatique entre tentatives. Si les tentatives sont épuisées, il invite à réessayer avec une nouvelle version plus tard.
- **Échec technique :** une explication prédéfinie et sûre propose de générer une nouvelle version.
- **Rejet de sécurité du contenu :** vérifiez la scène et les références avant de créer une version. Les contrôles de sécurité ne sont pas contournés.

Les illustrations accessibles restent dans le storyboard avec un bouton **Télécharger la case**, même si d’autres cases ou la composition échouent. Un PNG de planche disponible peut être téléchargé et contenir des emplacements réservés. L’alerte de **Résultat** nomme les cases en échec, conserve leur état et leur message sûr existants dans **Comprendre les échecs**, puis ouvre la première case concernée. En l’absence de catégorie historique, une explication technique générique remplace les anciennes informations du fournisseur.

Fermer la page n’interrompt pas la génération. Rouvrez le projet ou la génération pour retrouver la complétude, les compteurs et diagnostics enregistrés. Les événements de début et de fin ne font que demander une actualisation de l’API ; ils ne peuvent pas modifier le diagnostic eux-mêmes. Ils peuvent précéder la visibilité du dernier état ou de la dernière image : le frontend réessaie un nombre limité de fois et affiche chaque image dès son téléchargement. Tant que la planche est en attente ou en traitement, une actualisation toutes les cinq secondes compense les événements manqués et détecte la composition finale. Un téléchargement échoué ne modifie pas les compteurs et ne bloque pas les autres images. L’actualisation périodique réessaie les téléchargements manquants. Aucun rafraîchissement manuel n’est nécessaire en fonctionnement normal.

La file peut redélivrer les tâches dont l’échec n’a pas été géré. Au redémarrage d’une planche inachevée, les cases terminées sont réutilisées si leurs blobs existent. Une planche définitivement `Completed` n’est pas automatiquement rejouée, même si des cases ont échoué.

### Réessayer ou réviser une case

Pour les planches enregistrées avec des entrées figées, l’éditeur propose des actions ciblées :

1. **Réessayer une case en échec** réutilise ses entrées acceptées et le prompt effectif enregistré, sans demander d’images pour les autres cases. Un rejet de sécurité exige une modification appropriée ; les tentatives à l’identique sont interdites, y compris pour un échec technique antérieur dont le prompt a été rejeté depuis.
2. **Créer une autre version de case** fige le prompt révisé et l’utilise littéralement, sans réécriture automatique. Les personnages acceptés, les références, les réglages et la mise en page de la planche sont inchangés. Les autres modifications non enregistrées ne sont pas incluses.
3. Consultez l’historique des versions, leur progression et leurs éventuels échecs ou conseils de sécurité. L’image précédente réussie reste sélectionnée et accessible tant qu’une nouvelle version est en cours ou en échec.
4. **Sélectionnez explicitement une version réussie** pour l’utiliser sur la planche. La tâche recompose la planche sans générer d’images. Vous pouvez revenir à une version réussie antérieure ; aucune n’est remplacée automatiquement.

Une seule commande de case ou de composition peut être active par planche. En cas de conflit, actualisez la page : le travail d’un autre onglet n’est pas écrasé. Fermer puis rouvrir l’éditeur conserve les commandes acceptées, l’historique et la sélection. Après une interruption de soumission ou de mise en file, **reprenez la commande acceptée** plutôt que de créer une version. Cette reprise utilise l’identifiant enregistré, y compris après réouverture ; la détection des doublons de la file peut retarder une republication dans les dix minutes.

Les anciennes planches sans entrées conservées restent lisibles et téléchargeables. Créez une nouvelle version de planche avant de corriger une case. Si une recomposition échoue, l’ancien PNG reste accessible ; sélectionnez de nouveau la version réussie voulue pour relancer la composition. L’export EPUB attend une composition réussie de la sélection courante pour ne pas exporter silencieusement l’ancienne planche.

Les identifiants de tentative stables et les points de contrôle durables évitent de produire de nouveaux artefacts pour un doublon déjà traité et permettent de réutiliser les PNG sauvegardés. Ils ne garantissent **ni un seul appel au fournisseur ni une seule facturation**. Un délai dépassé après acceptation de la requête mais avant l’enregistrement de l’image laisse un résultat incertain ; réessayer peut déclencher une nouvelle requête.

### Modifier le lettrage d'une planche

Sur une planche enregistrée dans un projet, ouvrez **Résultat → Aller plus loin → Lettrage de la planche**. Le raccourci **Modifier le lettrage** de la bande d’état ouvre directement cette section. Créez un calque vide ou importez explicitement les dialogues conservés lors de la soumission de la planche guidée. L’importation utilise les dialogues et les intervenants approuvés pour cette planche, pas le scénario courant. Sur les planches anciennes ou libres sans dialogues conservés, commencez par une saisie manuelle. Si les dialogues dépassent les limites de l’éditeur, l’importation est indisponible plutôt que tronquée.

Sélectionnez une case, ajoutez une bulle ou un cartouche, puis modifiez son texte et son placement. Les positions et les dimensions sont exprimées en millièmes de la case ; les blocs numérotés montrent le placement et l’ordre de lecture, pas le résultat typographique final. Une bulle peut afficher le nom d’un intervenant conservé et pointer sa queue vers un ancrage distinct. La taille de police va de 10 à 150 millièmes du côté le plus court de la case. Utilisez les boutons d’ordre de lecture pour avancer ou reculer les blocs ; en cas de chevauchement, les derniers blocs sont dessinés par-dessus les précédents. Une planche accepte jusqu’à 64 blocs, 16 par case, 2 000 unités de code UTF-16 par bloc et 16 000 pour l’ensemble des blocs.

Enregistrez explicitement, puis rouvrez la même planche pour reprendre. Si un autre enregistrement a été validé entre-temps, l’atelier conserve vos modifications locales à l’écran et vous demande de recharger avant de réenregistrer. L’enregistrement est indisponible pendant l’illustration. **Résultat** et **Télécharger le PNG** utilisent la même image du calque enregistré sur l’assemblage courant. Si les illustrations sélectionnées changent, attendez le nouvel assemblage avant de télécharger le résultat à jour. Sans bloc, le PNG reste sans lettrage. Le lettrage n’appelle aucun modèle, ne met rien en file et ne modifie ni les entrées acceptées ni les illustrations sélectionnées. Les exports de cases et EPUB restent inchangés.

Le moteur renvoie le texte à la ligne avec les polices DejaVu Sans fournies, y compris les accents français. L’ancien réglage avec empattements utilise la police sans empattement et affiche un avertissement ; la composition des écritures complexes et la couverture Unicode complète ne sont pas prises en charge. Si l’aperçu signale un texte coupé, des caractères remplacés, une illustration manquante ou un bloc hors de la zone de texte approuvée, **Résultat** affiche une alerte et conserve les avertissements détaillés sous **Vérifier le lettrage**. Ajustez le placement ou la taille de police, puis enregistrez à nouveau. Si vous repérez du texte dans l’image d’une case sélectionnée, signalez-le dans l’éditeur d’illustration pour le vérifier dans **Résultat** pendant la visite en cours. Ce signalement manuel n’est pas sauvegardé et ne détecte ni ne retire le texte.

### Limites d’exécution et diagnostic des étapes

Le serveur limite les appels aux modèles, les tentatives d’exécution, les nouvelles tentatives par étape et la durée. Le même budget enregistré couvre les nouvelles livraisons par la file et les corrections ultérieures de cases. Réessayer une livraison ou rouvrir l’éditeur ne reconstitue pas le budget. Le délai inclut la file et l’attente entre tentatives. À l’épuisement du budget, la planche enregistre un motif d’arrêt lisible et conserve les images produites plutôt que de réessayer indéfiniment. Créez une nouvelle exécution de planche si d’autres appels sont nécessaires. La sélection et la composition des cases déjà enregistrées ne consomment pas le budget d’appels.

Ouvrez **Résultat → Aller plus loin → Détails de génération → Étapes et limites de génération** pour consulter les appels réservés, les tentatives, la date limite absolue, ainsi que l’état et la dernière mise à jour de chaque étape. Un état en cours ancien peut signaler une interruption. Les métadonnées persistées et la corrélation des exécutions, étapes et tentatives permettent de l’analyser sans lire le récit ni les prompts. La consommation historique inconnue est explicitement signalée.

Une réservation peut correspondre à un appel en échec ou d’issue incertaine, pas nécessairement à une image. Les traces distinguent les résultats fournisseur **inconnus** et l’usage de jetons indisponible. Le coût reste indisponible en l’absence d’une source tarifaire configurée et versionnée. Voir les [budgets durables des exécutions de BD](architecture.fr.md#budgets-durables-des-exécutions-de-bd) pour les réglages, le déploiement et les limites de mesure.

### Inspecter l’exécution du harnais créatif

Les planches de BD enregistrées exposent **Exécution du harnais créatif** dans la section repliée **Détails de génération**, sous **Aller plus loin** de l’onglet Résultat. Développez cette section pour voir chaque exécution de planche initiale, de candidat de case et de composition, avec les appels de modèle réservés, les tentatives démarrées et les conseils d’arrêt sûrs. Les anciennes planches peuvent ne pas avoir de registre avant l’exécution d’un nouveau travail ; aucun fait historique d’approbation ou de dépense n’est inventé.

Ce registre additionnel par exécution ne remplace ni ne reconstitue le budget partagé ci-dessus : les deux contrôles s’appliquent. Les planches initiales autorisent jusqu’à 64 appels applicatifs de modèle réservés, les candidats ciblés 8 et la composition 0. Chacune autorise au plus 5 exécutions démarrées sur l’ensemble des reprises, avec un délai de 25 minutes par exécution démarrée, aussi borné par l’échéance absolue de l’exécution logique pour le travail des modèles. Les compteurs restent consommés après interruption ; ils ne représentent ni des factures, ni l’usage de jetons, ni un budget global de projet. Les nouvelles tentatives fournisseur réservent un autre appel. Démarrer un nouveau candidat explicite crée une nouvelle exécution bornée dans le budget restant, pas une réinitialisation de l’un ou l’autre contrôle.

Le statut **En attente de votre choix** (`AwaitingReview`) signifie qu’un candidat utilisable a été enregistré, pas qu’il a remplacé l’image sélectionnée ni réussi une évaluation de qualité créative. L’alerte **Voir les versions** ouvre la scène concernée ; seule la sélection explicite enregistre `Accepted` et met en file une composition sans modèle. **Intervention requise** vous demande d’inspecter le problème et les versions enregistrés, puis de réessayer/réviser uniquement la scène affectée. Un échec persistant ou des limites épuisées ne peuvent pas provoquer une boucle silencieuse infinie. Fermer la page n’annule pas le travail en file ; la reprise après interruption du worker ou échéance conserve la progression enregistrée.

Les entrées de planche fondées sur un instantané sont bornées : 16 000 caractères de contexte partagé, 4 000 par scène/prompt effectif, 16 identités sélectionnées de 2 000 caractères maximum chacune et 16 références distinctes par scène. Toute nouvelle entrée surdimensionnée est rejetée plutôt que tronquée. Le système ne possède pas encore de bibles d’attributs visuels verrouillés, de surimpressions de dialogue indépendantes, de seuil automatique de qualité bloquant, de bouton d’arrêt pour le propriétaire, ni ces limites de registre d’exécution pour les étapes de livre. Les conseils facultatifs sur le scénario ci-dessus ne comblent pas ces lacunes.

## Exporter un livre numérique EPUB

Utilisez **Exporter en EPUB** depuis l’espace de travail du projet. Le téléchargement est effectué à la demande : l’utilisateur connecté obtient son livre directement via l’API authentifiée, sans workflow GitHub ni automatisation d’export. Terminez la génération et enregistrez vos modifications : l’action est désactivée si le contenu est incomplet ou modifié sans être enregistré. Laissez la page ouverte jusqu’au début du téléchargement de `<project-title>.epub`. Le nom du fichier est normalisé automatiquement.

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
    Store --> Progress[Notifier le propriétaire et afficher l’image dans le storyboard]
    Store --> Board[Recadrer à la taille de l’emplacement sans déformation]
    Error --> Blank[Utiliser un emplacement réservé sur la planche]
```

Les cases standard demandent des images de 1 024 × 1 024 pixels et les cases pleine largeur des images de 1 365 × 768 pixels. La composition recadre les images pour remplir les emplacements. L’aperçu et l’image source générée n’ont pas les mêmes dimensions.

## Créer un livre illustré

1. Saisissez une idée source et choisissez le format livre dans l’assistant.
2. Créez le projet et demandez un plan de 1 à 30 chapitres. La planification est mise en file et peut finir après la fermeture de la page.
3. Relisez les titres, résumés, événements liés aux personnages et notes de continuité. Enregistrez explicitement vos modifications.
4. Sélectionnez un chapitre. Générez son texte, modifiez-le au besoin et enregistrez.
5. Saisissez un prompt d’illustration ou laissez l’API le construire à partir des métadonnées du chapitre. Générez une image pour ce chapitre.
6. Répétez chapitre par chapitre ou utilisez l’action de génération des éléments manquants, qui coordonne les étapes inachevées de texte et d’image depuis le navigateur.

La demande de texte inclut le plan global actuel et le texte des chapitres précédemment générés. Ce contexte ne garantit pas la cohérence. Les illustrations utilisent la scène enregistrée et, lorsqu’elles existent, les photos des personnages liés au chapitre. Elles n’illustrent pas automatiquement tout le texte.

### Préparer ensemble le livre, les personnages et les scènes

Dans le mode Livre de l’assistant, **Tout préparer avec MAI** est une action secondaire à côté de **Préparer mon plan**, qui reste inchangée. Pour un livre sans chapitres, elle met en file une seule requête textuelle pour le plan, au plus six nouveaux personnages nommés, leurs apparitions par chapitre et une scène à illustrer par chapitre. La préparation continue après navigation ou fermeture de la page. Aucun texte de chapitre ni aucune image n’est généré, et aucune photo n’est envoyée à la planification. Une scène proposée vide laisse disponible le prompt d’illustration par défaut existant.

La carte **Votre livre est prêt à être rédigé et illustré** affiche le nombre de chapitres, un lien de relecture et les noms, apparitions et photos des personnages. Enregistrez les noms modifiés avec **Enregistrer le nom**, puis importez au plus quatre fichiers PNG/JPEG par envoi, de 10 Mio maximum chacun. **Personnages et photos** reste disponible après la génération. Le groupe **Personnages présents** de chaque chapitre permet de corriger ses liens ; **Garder mes modifications** les enregistre avec les autres champs.

**Rédiger et illustrer le livre** utilise la séquence existante : enregistrer, rédiger les chapitres inachevés dans l’ordre, puis générer leurs illustrations manquantes par lots. Gardez cette page ouverte. Les modifications de chapitres/noms non enregistrées et les opérations en cours désactivent l’action avec une raison visible. Une confirmation intégrée nomme les personnages sans photo et permet de continuer ; les photos sont facultatives et ne garantissent pas la fidélité de l’identité. La carte disparaît dès qu’un chapitre contient du texte ou une image.

Si la préparation attend encore son démarrage après une minute, choisissez **Renvoyer la même préparation**. Cette action renvoie la requête existante, sans nouvelle tentative auprès du modèle, avec un nouvel ID de livraison même si la livraison précédente a été mise en file de lettres mortes. Le dernier renvoi est enregistré avant l’envoi ; l’échec d’un ancien envoi ne peut pas l’annuler. Si l’envoi échoue, l’erreur est affichée, la préparation reste en attente et la même action redevient disponible après une minute. Si le résultat d’un appel réservé reste non confirmé après cinq minutes, le fournisseur l’a peut-être déjà exécuté et facturé. Sur un livre encore sans chapitres, choisissez **Relancer la préparation** et confirmez explicitement l’avertissement pour démarrer une nouvelle tentative avec le même nombre de chapitres. Cela peut entraîner une deuxième facturation. Aucun réessai n’est automatique et un résultat tardif de la requête remplacée ne peut ni remplacer la nouvelle tentative ni écraser votre travail.

Un échec affiche une raison précise en français, **Réessayer** ou **Créer le plan sans personnages**. La réouverture conserve le nombre de chapitres demandé. Réessayer démarre une nouvelle requête textuelle, potentiellement facturée. Une sortie invalide ou des entrées modifiées n’appliquent pas partiellement le plan, les personnages et les liens et ne remplacent pas le travail de l’auteur. Kickoff ne s’exécute pas sur un plan existant ; **Recréer le plan** reste une action distincte. Une livraison répétée terminée ou terminale ne rejoue pas l’appel réservé.

### Flux du livre et des images de chapitre

```mermaid
flowchart TD
    Idea[Créer un projet de livre à partir d’une idée] --> Plan[Mettre la planification en file]
    Plan --> Worker[Tâche dédiée au plan de livre]
    Worker --> Review[Interroger le plan, relire et modifier les chapitres]
    Review --> Save[Enregistrer le plan et les modifications de texte]
    Save --> Choose{Choisir une action pour le chapitre}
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

- **Planification :** mise en file durable et interrogée par le navigateur. Une soumission échouée peut être répétée sans créer un autre projet.
- **Recréation du plan :** remplace les champs du plan. La tâche conserve les identifiants de chapitres, les liens aux personnages, le texte et les illustrations par position lorsque celle-ci existe encore. Un plan plus court retire les chapitres suivants du plan actuel. Vérifiez la cohérence des éléments conservés avec le nouveau plan.
- **Génération de texte ou d’images :** appels API au premier plan. Gardez la page ouverte jusqu’à la fin. La génération des éléments manquants n’est pas une tâche durable de livre entier.
- **Résultats indépendants :** le texte et l’image ont chacun leur état et leur erreur. L’échec de l’un n’invalide pas le résultat enregistré de l’autre.
- **Régénération d’image :** remplace l’image au chemin stable du chapitre. L’application ne conserve pas les anciennes versions d’illustration.
- **Modifications non enregistrées :** un avertissement s’affiche avant de quitter un contenu modifié. Ces modifications dans le navigateur ne constituent pas un point de contrôle durable.
- **Réouverture :** retrouve le contenu enregistré et l’état des étapes. Une requête interrompue peut nécessiter un nouvel essai explicite ; les interruptions du processus du livre entier ne sont pas reprises automatiquement.

## Interpréter les échecs et les résultats

| Situation | Comportement attendu ou action |
| --- | --- |
| Titre, nombre de cases, nombre de chapitres ou référence invalide | Corrigez la saisie avant de soumettre. |
| Planche en attente prolongée | La tâche peut être en file ou entre deux tentatives. Consultez les contrôles de déploiement pour inspecter les exécutions. |
| Réponse HTTP `429` du fournisseur | Les tentatives d’image attendent le délai demandé. Cela ne signale pas nécessairement un blocage. Une case passe explicitement en échec si les tentatives sont épuisées. |
| Case bloquée | Lisez l’erreur, révisez la demande de manière appropriée et créez une version ; ne contournez pas les contrôles de sécurité. |
| Échec technique de planche | Un échec isolé peut laisser un emplacement réservé dans une planche terminée. Un échec non géré est enregistré et peut provoquer une nouvelle livraison qui réutilise les cases terminées. |
| Notifications indisponibles | Actualisation toutes les cinq secondes pendant la génération. Si l’état reste ancien, vérifiez la connexion API ; l’exploitation peut inspecter les liaisons de notification Service Bus. |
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
