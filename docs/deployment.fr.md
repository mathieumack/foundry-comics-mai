# Déployer avec Azure Developer CLI

Langue : [English](deployment.md) | **Français**

Ce workflow provisionne un environnement pédagogique facturable, exclusivement pour découvrir les services Azure et les modèles MAI. Il ne constitue pas une recommandation de déploiement en production. Lisez d’abord les [prérequis](requirements.fr.md) et la [FAQ sur l’IA responsable](responsible-ai.fr.md).

## Activation du Studio et capacités produit

Le Studio n’a pas de drapeau de déploiement : les capacités BD et livre sont toujours disponibles dans l’API et le Web. L’ancien réglage `ASSISTANT_STUDIO_ENABLED` est retiré des options API, de `infra/main.bicepparam`, `infra/main.parameters.json`, `infra/main.bicep`, du module Container App actif et du workflow de déploiement GitHub, et `AssistantStudio:Enabled` n’existe plus. Aucun modèle, identité, rôle ou ressource n’est ajouté. Le Studio exige toujours un principal authentifié, la propriété du projet issue de la route, un consentement explicite pour la préparation et les autres actions payantes ou destructrices, des quotas de requêtes et le déploiement textuel existant. Le Web lit `/api/assistant/capabilities`, authentifié (`comicsOnly`, `canSeeImages` ; `401` sans principal), pas un drapeau compilé séparément. Le **28 décembre 2026**, le propriétaire a autorisé l’activation par défaut des capacités implémentées, puis demandé de supprimer l’interrupteur obsolète pour que le Studio soit disponible sans condition. Le [seuil historique du modèle reste NO-GO](assistant-studio-intent-evaluation.fr.md) : le déploiement est une décision du propriétaire, pas une réévaluation réussie ni une affirmation d’aptitude à la production.

Le Studio est la seule entrée Web pour créer et modifier des BD et des livres : la bibliothèque liste les deux formats et ouvre chacun sur `/studio/{projectId}`, et les anciens liens profonds y redirigent (consultez le [guide fonctionnel](functional-guide.fr.md#naviguer-dans-latelier)). Les éditeurs Web classiques que le Studio remplace ont été retirés par #147 ; les parcours qu’il ne remplace pas restent accessibles sous forme d’[outils ciblés de l’auteur](functional-guide.fr.md#utiliser-les-outils-de-lauteur) sous le canevas de l’assistant, et l’éditeur spatial de lettrage est conservé dans le Studio. Les anciens liens `/boards/new?generationId=` résolvent directement le projet du propriétaire connecté via `GET /api/generations/{id}`. Il n’existe aucun éditeur classique de secours : un échec de lecture des capacités, par exemple une API injoignable ou non authentifiée, affiche « Studio indisponible » avec seulement la bibliothèque et une nouvelle tentative. Aucune configuration ne masque le Studio ni ne refuse ses opérations API.

Supprimez toute valeur `ASSISTANT_STUDIO_ENABLED` restante de l’environnement azd sélectionné, du shell local ou des variables Actions du dépôt, ainsi que toute entrée `AssistantStudio__Enabled` ou `AssistantStudio:Enabled` JSON. Elles sont ignorées et ne peuvent plus désactiver le Studio ; le prochain provisionnement revu supprime l’ancienne variable d’environnement du Container App, et une variable restante sur une révision en service est sans effet. **Un simple `azd deploy` applicatif ne modifie pas les variables d’environnement du Container App**. Aucun environnement réel n’a été modifié ni inspecté par ce retrait, et aucune nouvelle campagne de modèle réel ni aucun smoke test payant n’a été exécuté.

| Drapeau produit | Défaut du déploiement normal | Disponibilité et limites d’action |
| --- | --- | --- |
| Studio | Aucun ; toujours disponible | Déploiement textuel existant ; capacité authentifiée ; familles d’intentions BD/livre réutilisant les services existants. La préparation et la génération payante exigent toujours un consentement. |
| Dictée | `SPEECH_DICTATION_ENABLED=true` (inchangé) | Garde de neuf régions, modèle/version API configurés, capacités authentifiées et navigateur compatible. |
| Narration | `SPEECH_NARRATION_ENABLED=true` (inchangé) | Garde de quatorze régions, voix/modèle configurés et capacités authentifiées ; aucune lecture automatique. |

Aucun autre drapeau produit global n’a été identifié pour le moteur déterministe de changements, l’édition du lettrage, la préparation, la génération ou les exports existants. Validations, commandes auteur explicites, quotas et contrôles d’accès restent inchangés. Cela n’active ni routes de débogage, ni traces de contenu brut, ni réseau public, ni déploiements supplémentaires de modèles/ressources.

Les paramètres API facultatifs `AssistantStudio__RequestsPerMinutePerUser` (20 ; 1–60), `MaxOutputTokens` (2 048 ; 256–2 048), `MaxInputTokens` (13 000 ; 2 048–13 000), `DeadlineSeconds` (60 ; 5–60) et `HistoryTurns` (8 ; 0–8) règlent les limites initiales. Le routeur utilise réellement un appel et une opération, sans réessai SDK. Les limites sont par instance et non distribuées ; l’entrée est bornée prudemment en octets. Des réglages invalides empêchent le démarrage.

## Mise à niveau progressive de la préparation des livres

Déployez le consommateur Jobs/`bookplanjob` mis à jour avant d’activer le producteur Kickoff de livres de la nouvelle API. L’indicateur du message de schéma 1 et les champs du document sont additifs : une ancienne tâche ignore `Kickoff` et crée un plan simple que le Web affiche sans distribution. Les plans ordinaires, chapitres et photos existants ne nécessitent aucune migration. Cet ordre n’ajoute ni infrastructure, ni file, ni workflow de déploiement ; consultez l’[architecture de préparation des livres](architecture.fr.md#préparation-initiale-des-livres).

## 1. S’authentifier

Azure Developer CLI gère l’environnement et le déploiement. Azure CLI est également nécessaire au hook de détection de l’hôte de capacités et pour déterminer le principal de déploiement.

```powershell
azd auth login
az login
```

Assurez-vous que les deux CLI ciblent le même locataire et le même abonnement.

Pour GitHub Actions, consultez [Configurer GitHub Actions](#configurer-github-actions) après avoir sélectionné l’environnement local.

Le workflow de déploiement versionné appelle d’abord le [workflow de validation sans informations d’identification](../.github/workflows/validate.yml). Les deux projets de tests, le build de la solution, la compilation du graphe Bicep actif et les liens Markdown locaux doivent être validés avant le démarrage du job de déploiement Azure. Les vérifications des PR et la préparation de Copilot ne reçoivent pas d’informations d’identification de déploiement ; consultez le [développement avec les agents](agent-development.fr.md) pour la protection des branches et la préparation de l’environnement des agents.

## 2. Créer un environnement

```powershell
azd env new
azd env set AZURE_LOCATION swedencentral
azd env set IMAGE_GENERATION_MAX_PARALLELISM 3
azd env set GENERATION_JOB_MAX_EXECUTIONS 3
$principalId = az ad signed-in-user show --query id --output tsv
azd env set DEPLOYER_PRINCIPAL_ID $principalId
```

Choisissez un nom d’environnement court, car il entre dans la composition des noms de ressources Azure. `AZURE_SUBSCRIPTION_ID` est sélectionné par `azd env new` et stocké uniquement dans le répertoire ignoré `.azure`.

`IMAGE_GENERATION_MAX_PARALLELISM` limite les requêtes au fournisseur d’images au sein de chaque lot de planche ou de livre (de 1 à 16, valeur par défaut : 3). Réduisez cette valeur lorsque le quota du fournisseur est limité.

`GENERATION_JOB_MAX_EXECUTIONS` limite indépendamment les exécutions simultanées des workers de planches, de plans de livres et de préparation de BD (de 1 à 10, valeur par défaut : 3). Le nombre maximal de requêtes d’images de planches simultanées est le produit de cette valeur et de `IMAGE_GENERATION_MAX_PARALLELISM` ; ajustez les deux valeurs au quota du fournisseur.

## 3. Valider les prérequis

Confirmez les noms, versions et capacités des modèles, leur disponibilité régionale et les quotas indiqués dans les [prérequis](requirements.fr.md). Confirmez que vous avez l’autorisation de créer des attributions de rôles et, sauf si vous réutilisez une application d’authentification existante comme décrit ci-dessous, des applications Entra. Exécutez ensuite :

```powershell
az bicep build --file .\infra\main.bicep --stdout > $null
azd show --output json
dotnet build .\src\MaiImageGenerator.slnx
```

La compilation locale ne valide ni les autorisations réelles, ni la disponibilité des modèles, ni les quotas, ni les politiques. Examinez un résultat de contrôle préalable ou de simulation what-if dans l’abonnement visé avant le provisionnement ; ne considérez pas cet exemple comme prêt pour la production.

### Choisir la gestion de l’application d’authentification

Par défaut, le provisionnement crée ou met à jour l’application d’authentification Entra, son principal de service, son étendue d’API et ses URI de redirection SPA via Microsoft Graph. Laissez `EXISTING_ENTRA_CLIENT_ID` vide pour conserver ce comportement.

Pour réutiliser une application sans aucune recherche ni modification d’application via Graph, définissez son **ID d’application (client)**, et non son ID d’objet ni l’ID client de l’identité de déploiement :

```powershell
azd env set EXISTING_ENTRA_CLIENT_ID <authentication-application-client-id>
```

L’application existante doit se trouver dans le locataire du déploiement et prendre en charge à la fois la SPA et l’API : connexion monolocataire, jetons d’accès v2, étendue déléguée `access_as_user`, ainsi que les autorisations déléguées et le consentement requis (Microsoft Graph `User.Read` et sa propre étendue d’API, comme dans l’application gérée). Son URI d’identificateur d’API par défaut est `api://comics-<environment-name>`. Si elle expose une autre URI, définissez également :

```powershell
azd env set EXISTING_ENTRA_API_AUDIENCE <existing-api-identifier-uri>
```

Un administrateur doit configurer séparément les URI de redirection SPA : `https://<static-web-app-hostname>` et `https://<static-web-app-hostname>/authentication/login-callback`. Pour le développement local, ajoutez également `http://localhost:5173`, `http://localhost:5173/authentication/login-callback` et `https://localhost:7148/authentication/login-callback`. Récupérez l’origine déployée dans `SERVICE_WEB_URI` ; mettez à jour les redirections si cette origine change.

En mode réutilisation, aucun des deux modules Graph ne s’exécute, y compris les mises à jour des redirections et la création du principal de service. L’authentification de l’API et la configuration du frontend reçoivent toujours l’ID client, l’audience et l’étendue sélectionnés par les sorties habituelles. `AZURE_ENTRA_CLIENT_ID` reste une **sortie**, et non l’entrée qui sélectionne ce mode : un déploiement précédent ne peut donc pas désactiver silencieusement la gestion de l’application. Pour revenir au mode géré, définissez `EXISTING_ENTRA_CLIENT_ID` sur une chaîne vide ; ne le faites que pour une application gérée par ce déploiement, car il ne prend pas en charge l’adoption d’inscriptions existantes arbitraires.

## 4. Provisionner et déployer

```powershell
azd up
```

La commande effectue les opérations suivantes :

1. Le hook `preprovision` interroge les deux hôtes de capacités Foundry et définit `DEPLOY_FOUNDRY_CAPABILITY_HOST`, ou s’arrête si le déploiement est indéterminé, en échec ou partiel.
2. Bicep crée les ressources, le réseau privé, les identités et les attributions RBAC, y compris Azure SignalR Service en mode Default. Il gère l’application d’authentification et les redirections uniquement lorsqu’aucun ID client existant n’est fourni.
3. `azd` construit à distance et déploie les conteneurs de l’API, de la génération de planches, de la génération de plans de livres et de la préparation de BD.
4. Le hook web `prepackage` écrit `appsettings.Production.json` à partir des sorties Bicep et publie l’application Blazor.
5. `azd` déploie le frontend dans Static Web Apps.

Le fichier appsettings de production versionné n’est qu’un modèle neutre. Ne le remplacez jamais manuellement par des valeurs propres à un locataire.

## 5. Vérifier

Après un déploiement, vérifiez que la nouvelle révision de l’API reçoit le trafic dans Container Apps et qu’Application Insights affiche des requêtes traitées par cette révision. `azd deploy` peut se terminer alors que la révision précédente traite encore les requêtes. Connectez-vous, ouvrez une bande dessinée dans le Studio et vérifiez que son scénario, son storyboard et sa distribution enregistrés sont lisibles avant de lancer une nouvelle génération.

Dapr peut recevoir un `404` lors de son appel de démarrage facultatif à `/dapr/config` ; ce n’est pas une erreur d’appel API du navigateur. Le conteneur de l’API définit `COSMOS_DISABLE_IMDS_ACCESS=true` pour ignorer la sonde facultative de métadonnées de machine virtuelle du SDK Cosmos DB, sans modifier l’authentification par identité managée.

Utilisez `azd env get-values` localement pour examiner les sorties de déploiement. Ouvrez `SERVICE_WEB_URI` et connectez-vous. Dans le Studio, soumettez une petite planche (demandez la planche et confirmez la proposition Paid) et confirmez que la file Service Bus `generation-jobs` déclenche uniquement le job de génération de planches, que les messages de notification des cases parviennent à l’API, que le job se termine et que les artefacts sont téléchargeables. Créez ensuite un livre depuis la zone d’idée du Studio et confirmez que `book-plan-jobs` déclenche uniquement le job de génération de plans de livres et que la carte de préparation passe de l’état en attente à l’état terminé. Vérifiez que le navigateur obtient l’étendue d’API, que l’API accepte le jeton, que les jobs utilisent l’identité managée et que la télémétrie parvient à Application Insights.

Pour la préparation de BD, confirmez que `comic-preparation-jobs` possède son propre job Container Apps et que `ServiceBus__ComicPreparationWorker` est à `true` sur ce job, et non sur celui de planification de livres. Une lecture authentifiée du statut ne doit rien mettre en file. Un test réel approuvé peut ensuite soumettre un brief synthétique par l’[API de préparation](architecture.fr.md#préparation-de-bd-en-arrière-plan) et vérifier que la proposition persiste sans création de planche ni appel au modèle d’image.

Évitez de partager la sortie complète de l’environnement dans les issues, car elle contient des identifiants et points de terminaison propres au déploiement.

### Vérifications fonctionnelles de bon fonctionnement

| Vérification | Résultat attendu |
| --- | --- |
| Créer une bande dessinée dans le Studio et confirmer une proposition de planche | Une version enregistrée apparaît ; les cases et la planche finale deviennent accessibles via l’API. |
| Fermer puis rouvrir le projet dans le Studio | L’exécution en arrière-plan se poursuit et la progression enregistrée peut être récupérée. |
| Garder le panneau du Studio ouvert pendant la génération | Le Studio interroge l’état enregistré de la planche toutes les cinq secondes : chaque image terminée apparaît donc avant la fin de la planche, sans clic ni actualisation manuelle. |
| Consulter la progression des cases | Les files de notification Service Bus atteignent les callbacks Dapr de l’API et l’API publie toujours via SignalR, mais le Web n’a aucun abonné SignalR : la progression du Studio provient de l’interrogation périodique toutes les cinq secondes de l’état et des artefacts enregistrés. Vérifier les états de chaque case ainsi que l’état de la planche. |
| Rendre temporairement l’API injoignable depuis le navigateur pendant une planche active | L’interrogation périodique du Studio s’arrête à la première lecture d’état en échec et affiche une erreur (par exemple que le journal de génération n’a pas pu être vérifié et que les états affichés peuvent être anciens) ; l’exécution du job n’est pas affectée. |
| Créer un livre et demander un plan court | L’API renvoie `202` ; seul le job de plans de livres le consomme ; l’interrogation périodique récupère le plan terminé. |
| Appliquer une modification de chapitre, puis confirmer les propositions de prose et d’image | La dépendance d’image utilise `/mai/v1/images/generations` ; la réponse est `Completed` et le PNG propre au propriétaire est récupérable. |
| Rouvrir le livre | Le plan, la prose, l’image et les erreurs par étape enregistrés sont conservés après la navigation. |
| Supprimer une bande dessinée terminée et un livre terminé depuis la bibliothèque | Une confirmation est requise ; la carte ne disparaît qu’après la suppression de tous les enregistrements et de toutes les versions de blobs propres au propriétaire. |
| Utiliser un second compte de test autorisé | Les ID de projets et d’artefacts du premier compte n’exposent pas ses données. |

Utilisez des données synthétiques et un petit nombre de chapitres ou de cases pour limiter les coûts. Ne soumettez pas délibérément de contenu dangereux pour tester les parcours de sécurité. Il s’agit de vérifications manuelles de bon fonctionnement ; des [tests unitaires et de rendu automatisés](architecture.fr.md#développement-et-validation) existent, mais il n’y a pas de suite automatisée de tests de bout en bout sur un environnement réel. Après avoir déployé un nouveau build Web, rechargez une fois les onglets de navigateur déjà ouverts pour charger ses nouveaux assemblies avant les tests.

Le compte de stockage désactive volontairement la suppression réversible des blobs afin que la suppression confirmée d’un projet soit définitive. Le versionnement des blobs reste activé pour les écrasements ordinaires ; l’API de suppression retire toutes les versions et tous les instantanés sous les préfixes du projet avant de supprimer les enregistrements Cosmos. Reprovisionnez l’infrastructure avant de vous appuyer sur ce comportement dans un environnement existant.

## Dictée vocale

La dictée des BD et livres réutilise le compte Foundry privé sans clés et l’identité managée de l’API. **Il n’y a aucun déploiement de modèle MAI-Transcribe**, aucune ressource/file/secret/attribution de rôle supplémentaire. Les régions compatibles documentées sont `centralindia`, `centralus`, `eastus`, `northeurope`, `southeastasia`, `swedencentral`, `westeurope`, `westus`, `westus2` ; `main.bicep` désactive la fonction partout ailleurs.

| Paramètre azd | Valeur par défaut | Configuration API |
| --- | --- | --- |
| `SPEECH_DICTATION_ENABLED` | `true`, soumis à la garde régionale | `Speech__Dictation__Enabled` |
| `SPEECH_DICTATION_MODEL` | `MAI-Transcribe-2.5` (repli `MAI-Transcribe-2`) | `Speech__Dictation__Model` |
| `SPEECH_DICTATION_API_VERSION` | `2025-10-15` | `Speech__Dictation__ApiVersion` |
| Sortie Foundry existante | Endpoint privé à sous-domaine personnalisé | `Speech__Endpoint` |

Les valeurs locales API sont : désactivé, cinq minutes, 500 indices (200 pour le modèle 2) et six requêtes/minute/propriétaire/instance. Les substitutions facultatives sont bornées par la validation au démarrage. Provisionnez avant de déployer pour appliquer Bicep ; pour revenir en arrière/maintenir, utilisez `azd env set SPEECH_DICTATION_ENABLED false`, puis un provisionnement relu. La politique Web `Permissions-Policy` autorise `microphone=(self)` tout en désactivant caméra/géolocalisation. Le navigateur nécessite HTTPS ou loopback, `getUserMedia`, AudioContext et AudioWorklet ; un client incompatible permet la saisie sans bouton de dictée.

L’adaptateur HTTP commence avec `Authorization: Bearer <jeton-Entra>` pour l’étendue `https://cognitiveservices.azure.com/.default`, jamais une clé d’abonnement. **Non vérifiés en conditions réelles :** forme exacte du bearer, routage Speech privé, suffisance du rôle existant **Cognitive Services User**, et envoi multipart de 10 Mo via l’ingress Container Apps. Depuis un environnement autorisé du réseau privé, vérifiez `GET /api/speech/capabilities` et transcrivez un WAV synthétique PCM16 mono 16 kHz via l’API authentifiée. Consignez état, forme du jeton et suffisance RBAC, sans jeton/audio/transcription. Si le service exige la forme Speech `aad#<resourceId>#<token>`, ajustez uniquement l’adaptateur `ISpeechTranscriber` et ses tests HTTP ; si un 403 prouve l’insuffisance du rôle, examinez **Cognitive Services Speech User**, sans activer de clés/accès public ni ajouter aveuglément des attributions en double.

La `definition` multipart construite côté serveur est :

```json
{"enhancedMode":{"enabled":true,"model":"MAI-Transcribe-2.5","modelOptions":{"transcribeStyle":"clean","timestamps":"none"}}}
```

La détection de langue est automatique ; seul un échec d’identification déclenche un réessai unique avec `"locales":["fr"]`. Le backend ajoute les indices de projet, pas le navigateur. Surveillez les résultats, secondes d’audio et latences `MaiStudio.Speech` pour les limitations, indisponibilités et `auth_failed`. Les valeurs documentées de la ressource sont 600 requêtes/minute et 100 heures d’audio/jour ; le limiteur par instance ne garantit pas le quota global. Statut préversion/disponibilité, tarifs actuels et qualité réelle nécessitent une confirmation distincte. Consultez l’[architecture](architecture.fr.md#dictée-vocale) et la [confidentialité](responsible-ai.fr.md#quelles-données-la-dictée-traite-t-elle).

## Narration vocale

La narration de BD/case et de chapitre de livre réutilise le compte Foundry privé, son sous-domaine et l'identité managée API existants. Aucun déploiement de modèle, ressource, rôle supplémentaire, clé, SDK ou changement de politique microphone/lecture automatique n'est nécessaire. Les quatorze régions prises en charge sont `francecentral`, `eastasia`, `southeastasia`, `eastus`, `canadacentral`, `eastus2`, `westus`, `westeurope`, `northeurope`, `westus2`, `westus3`, `centralindia`, `swedencentral`, `japaneast`. `main.bicep` combine le paramètre explicite avec cette garde régionale.

| Paramètre azd | Valeur par défaut | Configuration API |
| --- | --- | --- |
| `SPEECH_NARRATION_ENABLED` | `true`, soumis à la garde régionale | `Speech__Narration__Enabled` |
| `SPEECH_NARRATION_MODEL` | `MAI-Voice-2.1-Flash` (`MAI-Voice-2.1` sélectionnable) | `Speech__Narration__Model` |
| Sortie Foundry existante | Endpoint privé à sous-domaine personnalisé | `Speech__Endpoint` |

Les valeurs locales API sont : narration désactivée, `fr-FR`, voix préconstruites `fr-FR-Harper`/`en-US-Harper` avec `narrator`, `audio-24khz-96kbitrate-mono-mp3`, 4 000 caractères/passage, 30 000 caractères normalisés/chapitre et 20 requêtes de synthèse/minute/propriétaire/instance. Les substitutions facultatives `Speech:Narration` sont validées au démarrage. `GET /api/speech/capabilities` expose l'activation audio et les langues autorisées ; les GET de transcription restent disponibles lorsque la synthèse est désactivée. Provisionnez avant de déployer pour appliquer Bicep. Pour une maintenance relue, définissez `SPEECH_NARRATION_ENABLED false` puis provisionnez ; la dictée reste configurée indépendamment.

**Spike observé le 25 décembre 2026 :** une console autorisée du conteneur API existant a utilisé son identité managée actuelle sur **`POST /tts/cognitiveservices/v1`**, avec un **`Authorization: Bearer <jeton-Entra>` simple** pour Cognitive Services. Le rôle existant **Cognitive Services User** du compte a suffi ; aucune attribution Speech User n'existait ni n'a été ajoutée. Harper Flash en français a renvoyé HTTP 200 `audio/mpeg` : 22 464 octets / 1 872 ms sans style et 10 080 octets / 840 ms avec `narrator`. Les deux échantillons ont été décodés et ont passé les états arrêté/lecture/arrêté du décodeur MP3 natif Windows, avec lecture muette. Accès public et authentification locale sont restés désactivés. La première variante documentée a réussi ; ni `aad#`/`Speech__ResourceId` ni le repli SDK n'ont été nécessaires. Aucun jeton, ID de ressource ou contenu privé n'a été consigné.

Ce spike n'est ni un contrôle de bout en bout des nouvelles routes déployées ni une évaluation de qualité vocale. Après déploiement relu, utilisez un contexte autorisé du réseau privé et une BD/un livre synthétiques authentifiés pour vérifier capacités, routes de plan/audio dans le périmètre du propriétaire, modifications du texte enregistré et liste de lecture réelle. Consignez séparément navigateur, clavier et lecteur d'écran, dont Safari/iOS si disponibles ; les tests unitaires/rendu/JS ne prouvent pas ces éléments. Le modèle en préversion publique n'a pas de SLA et n'est pas recommandé pour la production ; un échec laisse la transcription utilisable. Surveillez résultats, nombres de caractères synthétisés et latence `MaiStudio.Speech` sans journaliser les corps. Consultez l'[architecture](architecture.fr.md#narration-à-la-demande), les [contrôles utilisateur](functional-guide.fr.md#écouter-une-planche-une-case-ou-un-chapitre-de-livre) et la [confidentialité](responsible-ai.fr.md#quelles-données-la-narration-traite-t-elle).

## Redéployer

Utilisez `azd deploy` pour les modifications purement applicatives et `azd provision` lorsque l’infrastructure change. `azd up` effectue les deux.

Pour passer à `MAI-Image-2.7`, exécutez `azd provision` avant `azd deploy` afin que Foundry crée le nouveau déploiement et que les paramètres des services soient mis à jour. Le provisionnement incrémentiel conserve le déploiement nommé `MAI-Image-2.5-Pro` dans les environnements existants. Ne le supprimez pas tant que des planches peuvent encore avoir besoin de générer ou de retenter des cases à partir d’instantanés qui le référencent.

Lors de la mise à niveau d’un déploiement existant vers les [instantanés de bible visuelle](architecture.fr.md#entrées-de-bd-immuables-et-corrélation), déployez d’abord le consommateur de planches avec `azd deploy generationjob`, puis les nouveaux services `api` et `web`. Le workflow GitHub de déploiement respecte cet ordre. Le nouveau job lit toujours les instantanés et les messages existants. Ne rétablissez pas un worker sans prise en charge de la v3 tant que des planches v3 peuvent être soumises, livrées ou relancées.

Les connexions du projet Foundry deviennent la propriété de l’hôte de capacités après le premier déploiement. Le hook preprovision ignore ces ressources immuables uniquement lorsque les deux hôtes sont `Succeeded`. Ne supprimez pas le hook sans remplacer ce comportement.

### Détection des hôtes de capacités et substitutions

Le hook lit l’environnement azd sélectionné, avec priorité aux paramètres du processus, et exige un abonnement et un nom d’environnement résolus. Il utilise `AZURE_RESOURCE_GROUP` ou la valeur par défaut `rg-<environment-name>`. Dans ce groupe, il sélectionne le compte `AIServices` par son tag `azd-env-name` **ou** son nom déterministe du template : `<cognitiveServices-prefix>foundry-<environment>-<location-abbreviation>-01-<three-character-suffix>`, avec le préfixe lu dans `infra/abbreviations.json` et une correspondance insensible à la casse dont le nom d’environnement est échappé pour l’expression régulière. La ressource de compte n’applique pas de tags ; les comptes sans tag portant le nom du template sont donc pris en charge et `test` ne correspond jamais à `test-dev`. Le projet reste le nom fixe `foundry-iq-project`. L’absence de correspondance alors que des comptes AIServices existent, ou plusieurs correspondances, arrête le provisionnement et affiche les noms de ressources découverts avec les détails sensibles expurgés. Un test de non-dérive vérifie les contrats de nommage Bicep actifs ; aucun tag de ressource Azure n’est modifié.

`caphostacc` (compte) et `caphostproj` (projet) sont interrogés par nom (GET) et par LIST avec l’API ARM stable `2025-06-01`. Seule une erreur explicite d’API non prise en charge autorise le repli borné vers `2026-03-15-preview`. Chaque sonde affiche son niveau, son opération, sa version d’API, son résultat et son `provisioningState` ; les détails d’erreur sont affichés avec identifiants et URL expurgés. JSON vide/invalide, pagination incomplète, résultats GET/LIST incohérents, erreurs d’authentification, limitation de débit et autres réponses indéterminées arrêtent le provisionnement. Ils ne deviennent jamais un `true` automatique.

| État observé | Décision automatique |
| --- | --- |
| Groupe ou compte absent ; projet absent sans hôte de compte ; deux hôtes explicitement absents | `true` : créer les connexions et hôtes pour un premier déploiement. |
| Deux hôtes existants et `Succeeded` | `false` : omettre les trois connexions BYO et les deux hôtes. |
| Un seul hôte existe, y compris un hôte de compte sans projet | Arrêt pour examen par le propriétaire ; déploiement partiel. |
| Un hôte existe dans l’état `Failed`, `Canceled`, transitoire ou inconnu | Arrêt pour examen par le propriétaire ; aucune réparation de ressource n’est tentée. |
| Résultat indéterminé ou découverte ambiguë | Arrêt avec diagnostic exploitable. |

`FOUNDRY_CAPABILITY_HOST_MODE` est une entrée distincte et journalisée : `auto` par défaut, `deploy` uniquement pour des hôtes dont l’absence est prouvée, ou `skip` pour omettre explicitement connexions/hôtes. Les substitutions exigent toujours des sondes concluantes et ne contournent jamais les contrôles d’état en échec/partiel. `deploy` refuse les hôtes existants. Configurez-la localement avec :

```powershell
azd env set FOUNDRY_CAPABILITY_HOST_MODE auto
```

En CI, utilisez la variable Actions facultative du même nom. `DEPLOY_FOUNDRY_CAPABILITY_HOST` est exclusivement une sortie calculée, pas une substitution : les anciennes valeurs persistées ou du processus sont recalculées à chaque exécution. Le hook enregistre la décision avec `azd env set`, relit cette seule valeur et affiche `azd persisted DEPLOY_FOUNDRY_CAPABILITY_HOST = ...`. N’affichez pas l’environnement complet dans des journaux publics.

### Migrer depuis Storage Queues

Cette version effectue un basculement direct du transport ; elle ne copie pas les messages des anciennes files Storage. Avant de provisionner un environnement existant, arrêtez les nouvelles soumissions sur l’ancien déploiement et attendez que `generation-jobs`, `book-plan-jobs` et les deux files de notification des cases soient vides et que leurs opérations persistées aient atteint un état terminal. Ne basculez pas pendant qu’un worker traite un message. Après vérification du déploiement Service Bus, supprimez les ressources Storage Queue orphelines uniquement après avoir confirmé qu’elles ne contiennent aucun travail récupérable ; le provisionnement ARM incrémentiel ne supprime pas les ressources omises du nouveau graphe.

Provisionnez l’infrastructure active avant de déployer l’application migrée. `azd deploy` remplace les images applicatives, mais n’applique pas les variables d’environnement de l’API déclarées par Bicep. Une API qui ne conserve que les anciens paramètres `Storage__JobsQueueName` ne peut pas soumettre de travail à Service Bus, même si l’espace de noms et les workers ont déjà été provisionnés.

L’API nécessite `ServiceBus__FullyQualifiedNamespace`, `ServiceBus__JobsQueueName` et `ServiceBus__BookPlanJobsQueueName` ; chaque worker nécessite l’espace de noms et le nom de sa propre file. L’espace de noms n’a aucune valeur de repli versionnée : une configuration manquante arrête le démarrage au lieu d’accepter des requêtes qui échoueraient ensuite sur un nom DNS fictif. Pour le développement local, fournissez `ServiceBus:FullyQualifiedNamespace` au moyen de variables d’environnement ou de secrets utilisateur.

Si la soumission d’une planche renvoie `500` avec une exception Service Bus `Name does not resolve`, comparez les variables d’environnement de la révision de l’API avec `infra/modules/hosting/container-app.bicep` avant de modifier le DNS privé. Restaurez les paramètres manquants à partir de l’espace de noms provisionné, ou exécutez la mise à niveau `azd provision` après examen, puis déployez. Vérifiez l’état persisté de la planche avant de la soumettre à nouveau : les échecs de soumission à la file laissent une planche en échec avec ses prompts d’origine. Un opérateur peut remettre exactement cette planche en file avec ses ID de propriétaire et de projet d’origine et son ID de planche comme ID de message Service Bus ; le worker existant la reprend sans recréer le projet ni perdre les cases terminées. Ne rejouez jamais une planche terminée ou en cours de traitement.

Si des notifications de progression manquent, vérifiez que les deux composants Dapr `panel-generation-started` et `panel-generation-completed` utilisent `bindings.azure.servicebusqueues`, et non `bindings.azure.storagequeues`. Le déploiement applicatif ne migre pas ces composants. Une file de notification qui grossit sans requêtes de callback à l’API indique un problème de liaison d’entrée ; des échecs de callback nécessitent plutôt l’examen des journaux Dapr et SignalR. Le SDK SignalR utilise explicitement les informations d’identification Azure Identity de l’API pour l’identité managée Container Apps.

Distinguez le transport du rendu : la réussite des callbacks de notification prouve seulement la livraison côté API, et l’interface Web n’a aucun abonné SignalR. Pour diagnostiquer un problème d’affichage, vérifiez l’état enregistré de la case via l’API, que l’interrogation périodique du Studio toutes les cinq secondes fonctionne, et le téléchargement authentifié de l’image. Utilisez la vérification du panneau du Studio et les tests de rendu ci-dessus ; ne régénérez pas une planche déjà réussie uniquement pour diagnostiquer l’affichage du navigateur.

Les nouvelles tentatives d’image respectent `retry-after-ms`, `x-ms-retry-after-ms` et `Retry-After` (secondes ou date HTTP). Le délai du fournisseur constitue un minimum et n’est pas tronqué par le plafond ordinaire de 30 secondes du délai exponentiel. Une réponse HTTP `429` sans délai valide entraîne une attente d’au moins une minute avant une nouvelle tentative. Les nouvelles tentatives restent limitées par `Foundry:ImageRetryCount` et l’annulation ; réduisez le parallélisme des images si le quota reste contraint. Une planche terminée peut contenir des cases de remplacement après des échecs individuels : examinez l’état de chaque case, et pas seulement celui de la planche, avant de déclarer la génération réussie.

## Configurer GitHub Actions

Installez GitHub CLI et authentifiez-vous avec `gh auth login`. Sélectionnez l’environnement local existant plutôt que d’en créer un second :

```powershell
azd env list
azd env select <environment-name>
azd pipeline config --provider github --auth-type federated -e <environment-name>
```

Pour une identité managée affectée par l’utilisateur, ne passez ni `--principal-id` ni `--principal-name` : dans azd 1.31.1, ces options recherchent un principal de service adossé à une inscription d’application, et non une identité managée. Exécutez la commande ci-dessus sans ces options. Si vous y êtes invité, sélectionnez `Federated User Managed Identity (MSI + OIDC)`, puis `Use existing User Managed Identity (MSI)`. Après la sélection, azd stocke la référence d’identité dans le paramètre local `AZURE_PIPELINE_MSI_CLIENT_ID` et la réutilise lors des exécutions suivantes.

Examinez les attributions de rôles et les sujets fédérés proposés. Acceptez les sujets détectés pour ce dépôt, y compris les éventuels ID numériques du propriétaire ou du dépôt ; ne les remplacez pas par un ancien format de sujet. Le workflow n’utilise pas d’environnement GitHub : les sujets de branche doivent donc correspondre à la branche déployée.

`azd pipeline config` lit les correspondances de variables dans `infra/main.parameters.json` ; azd 1.31.1 ne les découvre pas depuis `infra/main.bicepparam`. Les deux fichiers sont présents intentionnellement. Maintenez toutes les correspondances et valeurs par défaut synchronisées. Le provisionnement normal utilise `main.bicepparam`, y compris l’indicateur de l’hôte de capacités défini par le hook preprovision.

Vérifiez les variables Actions du dépôt après la configuration :

| Variable | Valeur |
| --- | --- |
| `AZURE_ENV_NAME` | Le nom de l’environnement local sélectionné. |
| `AZURE_LOCATION` | La région principale, normalement `swedencentral`. |
| `AZURE_RESOURCE_GROUP` | Le groupe de ressources cible existant. À définir explicitement lors de la réutilisation d’un environnement. |
| `AZURE_SUBSCRIPTION_ID` | L’ID de l’abonnement cible. |
| `AZURE_TENANT_ID` | Le locataire contenant l’identité de déploiement. |
| `AZURE_CLIENT_ID` | L’ID client/d’application de l’identité de déploiement. |
| `EXISTING_ENTRA_CLIENT_ID` | Secret de dépôt facultatif contenant l’ID client de l’application d’authentification. Lorsqu’il est défini, les deux modules Graph sont ignorés et les redirections sont gérées en dehors du CD. |
| `EXISTING_ENTRA_API_AUDIENCE` | URI d’identificateur d’API existante facultative ; par défaut `api://comics-<environment-name>`. Utilisée uniquement avec un ID client existant. |

Par exemple, copiez le groupe de ressources existant sans écrire d’identifiants de déploiement dans les fichiers suivis :

```powershell
$resourceGroup = azd env get-value AZURE_RESOURCE_GROUP
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($resourceGroup)) {
    throw 'Select and refresh the existing azd environment before configuring its resource group.'
}
gh variable set AZURE_RESOURCE_GROUP --body $resourceGroup
gh variable list
```

Le workflow transmet ces variables à `azd`, installe .NET 10 et authentifie à la fois `azd` et Azure CLI avec OIDC. L’authentification Azure CLI est requise par le hook preprovision ; `azd auth login` seul n’authentifie pas `az`. Les déploiements vers le même environnement sont sérialisés pour protéger le provisionnement de l’hôte de capacités.

L’étape explicite **Detect Foundry capability hosts** crée l’environnement azd local de CI et exécute le même détecteur avant `azd provision`. Sa sortie est visible même lorsque azd masque celle d’un hook non interactif réussi. Elle exporte l’indicateur calculé via `GITHUB_ENV` et le persiste dans azd, afin que la décision soit disponible dès le début de l’évaluation des paramètres. Le hook preprovision conservé la recalcule et refuse tout désaccord avec l’étape CI. Cela évite de dépendre de l’ordre d’évaluation hook/paramètres.

Si **Provision Infrastructure** échoue, **Print failed deployment operations** liste les déploiements de groupe de ressources en échec mis à jour depuis la décision de cette exécution, y compris les déploiements imbriqués tels que `foundry-capability-host`. Elle affiche le type/nom de ressource et le code/message d’erreur de chaque opération en échec, avec identifiants et URL expurgés. Elle n’affiche ni paramètres ni sorties de déploiement. Un échec de requête de diagnostic est une erreur explicite, pas un rapport vide réussi.

Dans la prochaine exécution sur `main`, recherchez `Foundry target: account=... project=foundry-iq-project accountHost=caphostacc projectHost=caphostproj`, les résultats et états GET/LIST, `azd persisted DEPLOY_FOUNDRY_CAPABILITY_HOST = false` et `DEPLOY_FOUNDRY_CAPABILITY_HOST = false (both hosts Succeeded; skipping immutable connections and hosts)`. La progression du reprovisionnement ne doit **pas** afficher les trois connexions BYO ni les deux hôtes (le module et la connexion de supervision indépendante peuvent apparaître). Les cinq déploiements (`generationjob`, `bookplanjob`, `comicpreparationjob`, `api`, `web`) doivent réussir ; chacun affiche `Deployment succeeded: <service>` uniquement après la réussite de sa commande azd. Une seconde exécution verte consécutive sur l’environnement inchangé constitue le jalon de livraison ; les contrôles locaux ne le prouvent pas.

Le workflow **Validate** existant exécute des contrôles sans identifiants Azure avec CLI simulées : premier déploiement, absence explicite, hôtes sains, états en échec/partiels, erreurs indéterminées, substitutions, persistance et transmission CI, en plus de la compilation Bicep active. Exécutez-les localement avec `pwsh -File .\scripts\test-caphost-idempotency.ps1`.

Le workflow s’exécute sur les push vers `main` et les déclenchements manuels, pas sur les pull requests. L’information d’identification fédérée configurée est limitée à une branche : déclenchez donc le workflow depuis `main`. Un déclenchement depuis une autre branche fait échouer la connexion Azure avec `AADSTS700213`, sauf si cette branche exacte dispose également d’une information d’identification fédérée. Ne faites de commit et de push du workflow et des correspondances d’infrastructure que lorsque vous êtes prêt : un push vers `main` provisionne des ressources facturables et déploie l’application.

L’identité du pipeline a toujours besoin d’autorisations de déploiement Azure/RBAC. Elle n’a besoin d’autorisations Microsoft Graph que lorsque `EXISTING_ENTRA_CLIENT_ID` est vide. Les attributions Azure Contributor/User Access Administrator n’accordent pas d’autorisations d’application Microsoft Graph. Pour retirer les droits Graph du CD après un premier déploiement privilégié, copiez l’ID client d’authentification dans le secret Actions du dépôt et l’audience dans la variable de dépôt facultative :

```powershell
$authenticationClientId = azd env get-value AZURE_ENTRA_CLIENT_ID
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($authenticationClientId)) {
    throw 'Provision or refresh the selected environment before reading its authentication client ID.'
}
$authenticationAudience = azd env get-value AZURE_ENTRA_API_AUDIENCE
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($authenticationAudience)) {
    throw 'Provision or refresh the selected environment before reading its authentication audience.'
}
gh secret set EXISTING_ENTRA_CLIENT_ID --body $authenticationClientId
gh variable set EXISTING_ENTRA_API_AUDIENCE --body $authenticationAudience
```

Ces valeurs sont des identifiants publics, mais l’ID client est stocké comme secret pour correspondre à la configuration de déploiement du dépôt. Le workflow les transmet à azd ; il n’utilise jamais `AZURE_CLIENT_ID` comme ID d’authentification de l’application. Les redirections et le consentement doivent déjà être configurés par un administrateur autorisé. Consultez les [prérequis](requirements.fr.md).

Il est recommandé de mettre azd à jour vers la version stable disponible, mais ne comptez pas sur une simple mise à niveau pour réparer des correspondances de paramètres manquantes.

## Résolution des problèmes

### La configuration du pipeline ne trouve pas une identité managée passée à `--principal-id`

Dans azd 1.31.1, `--principal-id` déclenche une recherche d’application même lorsque l’ID client fourni appartient à une identité managée valide. Une erreur mentionnant `could not find application` ne signifie donc pas que l’identité managée a été supprimée. Retirez l’option et utilisez le parcours de sélection d’identité managée décrit ci-dessus. Ne remplacez pas cette option par l’ID d’objet ou l’ID de ressource de l’identité et ne créez pas d’inscription d’application uniquement pour contourner l’erreur.

### La configuration du pipeline signale une invite locale sans variable associée

Une erreur telle que `parameter environmentName got its value from a local prompt ...` signifie que la configuration du pipeline ne peut pas associer un paramètre Bicep résolu à une variable d’environnement. Définir uniquement `AZURE_ENV_NAME` ne suffit pas lorsque le fichier de correspondance est absent.

Assurez-vous que `infra/main.parameters.json` existe et associe `environmentName` à `${AZURE_ENV_NAME}`, puis relancez la commande de configuration pour l’environnement sélectionné. Il associe également la région, les quatre images de conteneurs et l’indicateur de l’hôte de capacités, afin d’éviter que le paramètre obligatoire suivant n’échoue de la même façon. Les valeurs par défaut correspondent à celles de `main.bicepparam`, de sorte que les anciennes réponses vides aux invites d’images ne sont pas réutilisées pour la configuration du pipeline.

La commande n’est pas transactionnelle : des attributions de rôles, des informations d’identification fédérées et des variables de dépôt peuvent déjà exister lorsque la fusion des paramètres échoue. Examinez et réutilisez l’identité configurée plutôt que d’en créer une autre. Il n’est pas nécessaire de supprimer l’environnement local, de recréer les ressources Azure ni de passer à des secrets clients.

### `DEPLOYER_PRINCIPAL_ID` est vide

Récupérez et définissez l’ID d’objet de l’utilisateur connecté comme indiqué à l’étape 2. Pour la CI, définissez l’ID d’objet de l’identité d’automatisation.

### Un déploiement MAI est indisponible

Confirmez la version exacte du modèle dans la région et l’abonnement cibles. La disponibilité et les quotas varient indépendamment. Ne modifiez Bicep qu’après avoir choisi un remplacement pris en charge et mis à jour la documentation d’architecture et des prérequis.

### Une connexion de l’hôte de capacités est immuable

Exécutez `azd provision` depuis la racine du dépôt afin que le hook preprovision s’exécute. Pour des hôtes `Succeeded`, la détection automatique doit choisir `false`. Si elle s’arrête, examinez le niveau, l’API, le résultat et l’état de la sonde ; pour un échec d’accès/limitation de débit, corrigez le problème de lecture/authentification indiqué avant de réessayer, sans forcer `deploy`.

Pour des hôtes `Failed`/`Canceled` ou un déploiement partiel, arrêtez-vous et transmettez les preuves de sondes expurgées au propriétaire du dépôt. Si ARM renvoie `UserError: Update of capability is not currently supported`, consultez **Print failed deployment operations** pour le nom exact de ressource ; ne supposez pas qu’il s’agit de l’hôte de projet à partir de la seule progression azd. Aucune récupération automatique n’existe pour une configuration immuable. Ne supprimez, recréez ou renommez jamais le compte, projet, connexions, hôtes, Cosmos DB, Storage ou AI Search pour réparer ce déploiement, et n’utilisez jamais le démontage comme contournement. Toute récupération nécessitant une recréation est une décision séparée du propriétaire, pas une maintenance CI courante.

### L’authentification du frontend échoue

Exécutez `azd env refresh`, confirmez la présence des sorties Entra et redéployez le service `web`. Ne commitez pas les valeurs de production générées.

Lorsque vous réutilisez une application, vérifiez `EXISTING_ENTRA_CLIENT_ID`, son locataire, l’URI d’identificateur d’API, l’étendue et le consentement `access_as_user`, ainsi que la redirection SPA de rappel de connexion pour `SERVICE_WEB_URI`. Le provisionnement ne lit ni ne répare volontairement l’inscription dans ce mode.

### Le provisionnement échoue avec une erreur d’autorisation Microsoft Graph

Si le déploiement signale `Authorization_RequestDenied` ou des privilèges Graph insuffisants, utilisez un principal autorisé pour le mode géré ou fournissez `EXISTING_ENTRA_CLIENT_ID` avec une application d’authentification préconfigurée. Dans GitHub Actions, définissez le secret du dépôt, et pas seulement l’environnement azd local. Cela contourne uniquement la gestion des applications Graph ; les autres échecs, y compris les erreurs de l’hôte de capacités Foundry, doivent être étudiés indépendamment.

### L’accès à un service privé échoue

Vérifiez l’intégration VNet de Container Apps, l’état des points de terminaison privés, les liens DNS privés et les rôles de plan de données de l’identité managée.

### L’API des projets renvoie HTTP 500

Confirmez que la base de données Cosmos configurée est `core` et contient les conteneurs `projects`, `documents` et `references`, chacun partitionné par `/ownerId`. Réexécutez `azd provision` après une mise à jour de l’infrastructure si un conteneur obligatoire manque.

### Les mises à jour en direct SignalR échouent

L’interface Web ne s’abonne plus au hub de notifications : un problème SignalR n’affecte donc pas l’affichage de progression du Studio, qui interroge l’état enregistré toutes les cinq secondes. Il peut toutefois compter pour d’autres clients ou pour diagnostiquer le chemin de publication de l’API. Confirmez que l’identité de l’API possède à la fois SignalR App Server et SignalR REST API Owner sur la ressource SignalR. Le premier rôle prend en charge la négociation du hub et les connexions serveur ; le second permet à la liaison de sortie Dapr d’envoyer des événements ciblés sur le propriétaire. Réexécutez `azd provision` après toute modification de l’une de ces attributions.

### La génération reste en attente ou échoue de façon répétée

Examinez la bonne file Service Bus, sa sous-file de lettres mortes, l’historique d’exécution du job et les journaux Application Insights. Chaque worker reçoit un message sous un verrou PeekLock de cinq minutes et renouvelle ce verrou toutes les deux minutes pendant le traitement. En cas d’échec autorisant une nouvelle tentative, il abandonne immédiatement le message ; le cinquième échec de remise l’envoie dans la file de lettres mortes. KEDA peut exécuter jusqu’à `GENERATION_JOB_MAX_EXECUTIONS` workers pour chaque file.

Vérifiez l’état Cosmos conjointement avec les journaux de soumission à la file : la persistance et la mise en file sont deux opérations distinctes. Une planche peut rester `Pending` si la mise en file échoue après la persistance. La prose et les images des chapitres ne sont pas mises en file. En cas d’échec d’image de chapitre, corrélez la requête API avec sa dépendance dans Application Insights : le chemin de dépendance doit être `/mai/v1/images/generations` ; l’API persiste `ImageStatus=Failed` et renvoie des détails de problème `502` expurgés, sans le prompt ni le corps de réponse du fournisseur.

## Supprimer un environnement

N’exécutez cette commande que si vous souhaitez supprimer l’environnement sélectionné et ses contenus de formation enregistrés :

```powershell
azd down --purge
```

Examinez l’environnement et les ressources sélectionnés avant de confirmer. Le nettoyage de l’application Entra et la rétention propre aux services peuvent nécessiter un traitement distinct dans le locataire ou dans les services concernés. Vérifiez ensuite les ressources facturables restantes. Les bandes dessinées et livres peuvent être supprimés individuellement et définitivement depuis l’historique des projets authentifié.
