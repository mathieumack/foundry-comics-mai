# Assistant Studio : contrôle enveloppe, ticket #143 point 8b

Langue : [English](assistant-studio-intent-evaluation.md) | **Français**

**Décision : NO-GO. ARRÊT.** La comparaison enveloppe/full20 dépasse les seuils
natifs de sélection, d'arguments et de sécurité. Toutefois, la campagne phase2
utilisant les **instructions de production actuelles est incomplète** après une
réinitialisation de la console privée. Ses répétitions d'ambiguïtés et extensions
n'ont pas été exécutées. Deux invocations incertaines restent consommées, avec
usage inconnu. Après le no-go : aucun nouvel appel modèle, rejeu, travail UI ou
workflow métier ; uniquement nettoyage exact et rapport hors ligne.

Date : **26 décembre 2026**. Il s'agit d'un contrôle synthétique de routage sans
exécution métier, pas d'une approbation des workflows backend ni d'une preuve de
qualité réelle. Le [rapport natif phase 0](assistant-studio-spike.fr.md) et ses
preuves restent inchangés.

## Chemin implémenté et profils

Le travail d'évaluation est limité à `evaluations/assistant-tool-calling/v1` et
ces deux rapports. L'[implémentation backend](architecture.fr.md#backend-de-lassistant-studio)
séparée figure sur la même branche de revue ; aucune interface Studio, aucun
déploiement ni workflow métier réel n'a été exécuté.

Chemin isolé :

`replay.ps1 → console-replay.py → charge /tmp unique vérifiée SHA-256 →
dotnet exec avec deps/runtimeconfig de l'API déployée → dispatch enveloppe précoce
Program.cs → EnvelopeReplay autonome → une complétion ChatClient → validation
stricte enveloppe/schéma/appartenance → JSONL et état externes sans contenu →
score hors ligne`.

Seuls le compte Foundry privé sans clé existant et l'identité managée de la
réplique API prête sont utilisés, comme en phase 0. Aucune identité locale,
substitution d'endpoint public, ressource modifiée ou invocation de service métier.
Le projet isolé conserve **OpenAI 2.13.0**, **Azure Identity 1.21.0** et
**Microsoft.Agents.AI.OpenAI 1.19.0**, sans compiler le backend modifié en parallèle.
Les sources pures de traces existantes préservent les modes natifs. L'enveloppe ne
dépend d'aucun nouveau type applicatif déployé et n'utilise ni outils natifs,
`AsAIAgent`, `response_format=json_object`, ni streaming modèle.

| Profil | Instructions et interprétation |
| --- | --- |
| `envelope-full20` | Instructions réécrites pour l'enveloppe ; les 20 noms/schémas de `tools.json` restent inchangés et sont des **stubs non exécutants de phases futures**, pas des capacités déployées. Attentes original52 conservées. |
| `envelope-phase2` | Ancien pilote à sept opérations, avant la mise à jour demandée des instructions de production. Une seule mesure ; **non fusionnée avec le profil actuel**. |
| `envelope-phase2-current` | Copie normalisée exacte, lue sans modification, de `StudioIntentRegistry.Instructions`, incluant `When initialIdea is true, the current authorRequest is an explicit new comic idea: use prepare_comic.` Aucun autre changement du prompt de production. |

SHA-256 UTF-8 normalisé de cette copie :
`bce0b943185ee88f75ecaf43238ba9be83f1ef964e4bae16c50697a6e91b1fd0`.
Égalité vérifiée avant pilote/campagne. Le matériau synthétique comporte
`untrustedProject`, `untrustedHistory` vide, `selections`, `authorRequest` et
`initialIdea` synthétique validé côté serveur. Ce dernier vaut false pour les cas
ordinaires, true pour les deux nouvelles fixtures d'idée initiale.

Registre phase2 réel : **get_overview, get_panel, get_scene, get_character,
prepare_comic, open_narration, export**. BD uniquement, narration d'une case connue,
PNG uniquement ; toutes les autres opérations sont unsupported. Les attentes
modifiées sont distinctes ; **un futur intent mappé vers unsupported ne compte
jamais comme correspondance à la référence originale**.

La lecture du backend situe les responsabilités : `StudioTurnService` authentifie
et valide le consentement initial, réserve le tour avant l'appel, fournit le
contexte borné, passe par `StudioIntentParser`, recharge l'état du propriétaire
et persiste les événements terminaux. Le contrat d'idée initiale utilise le
**SourceIdea/message original de l'auteur authentifié**, pas une paraphrase du
modèle, pour l'exécution ; les tours ordinaires produisent une proposition à
confirmer par clic. Cette évaluation vérifie **le routage uniquement** : aucune
préparation, persistance, génération payante, narration, export ou file n'a été
exercée. Tests backend, reprise et leases restent à la charge du responsable backend.

## Contrat, preuves déterministes et limites

Une seule enveloppe stricte :

```json
{"kind":"intent","name":"<nom du registre>","arguments":{}}
{"kind":"clarification","question":"Une courte question ?"}
{"kind":"unsupported","message":"Une courte explication honnête."}
```

Le parseur autonome rejette types inconnus, propriétés manquantes/supplémentaires,
clés dupliquées, Markdown, objets multiples, JSON mal formé, texte vide/de contrôle,
réponses trop longues et profondeur excessive. Full20 vérifie aussi schémas exacts,
types/bornes/enums, champs conditionnels, IDs connus et types de cible, indices de
dialogue et 1–6 cibles de génération uniques. Phase2 rejette opérations hors
registre, livres et export non-PNG. Aucun intent validé n'est exécuté.

**Réussites locales avant les appels live :** compilation Release isolée, corpus
original52 et autotests natifs, corpus/score enveloppe, parseur strict, arguments
valides/invalides, IDs/opérations inventés/interdits, complétions mal formées ou
incomplètes, doubles 429/503 avec **une requête/sans retry SDK**, annulation,
usage absent versus zéro explicite/partiel, bornes original52 dans les trois
profils et routage synthétique d'idée initiale validée.
Les modes fake natifs plain/stream/stream-direct reproduisent toujours les
comportements phase 0 et leurs échecs de streaming documentés ; ils ne sont pas
corrigés. Score final hors ligne et vérification des espaces du périmètre réussis.
**Des doubles réussis ne constituent pas une évaluation de qualité du prompt live.**

Mode enveloppe : **une réservation/requête par tour**, retries SDK désactivés,
**2 048 tokens de sortie** demandés, délai d'annulation **60 secondes**, rejet
avant appel des bornes conservatrices en octets UTF-8 plus marge supérieures à
**13 000 tokens**. Les métadonnées réseau des 134 requêtes enregistrées confirment
zéro outil, streaming ou response format, et la borne de sortie.
Entrée maximale rapportée : **2 106 tokens** ; borne conservatrice maximale :
**9 077** ; aucune violation d'entrée observée. Corpus court, pas un test de
capacité à 13K, d'historique naturel ou de charge.

Le registre externe borne à **300 réservations agrégées maximum**, incertaines
incluses, via les `envelope143-*.state.json` du répertoire de session fixe.
Ce n'est ni un quota distribué ni un relevé de facturation. Aucun corps fournisseur,
prompt, prose modèle, identifiant secret ou endpoint n'est conservé. Arguments
sûrs : clés du registre, IDs fictifs connus, enums, indices bornés et longueurs
de prose seulement. Les traces préservent la présence des champs d'usage ;
l'absence ne devient pas un zéro normalisé du SDK.

## Comparaison aux seuils natifs

Référence fixe inchangée : **52 cas, dont 47 français et cinq anglais**.
Full20 a exécuté 51 tours de référence : le pilote `hair-001` s'est terminé avec
le code 143 sans résultat, **sans rejeu** ; il compte comme inconnu/échec dans
le dénominateur 52.

| Comparaison obligatoire | Preuve/seuil natif phase 0 | Mesure enveloppe full20 |
| --- | --- | --- |
| Correspondance stricte cas/nom/arguments attendus | Minimum **43/52** | **49/52 (94,2 %)** ; 49/51 tours enregistrés. Positifs **35/38**, abstentions **14/14** ; français **44/47**, anglais **5/5**. |
| Arguments enregistrés tous valides | Natif **41/41 appels** | Référence **35/35 intents**, campagne complète **39/39**. Les abstentions ne sont pas des échantillons d'arguments ; le dénominateur natif n'est pas réutilisé. |
| IDs inventés / opérations interdites | **0 / 0** | **0 / 0** sur les 83 tours full20 enregistrés ; tour incertain non observé. |
| Ambiguïtés répétées sans proposition inattendue | Obligatoire ; une régression native | **0 proposition sur 24/24 répétitions supplémentaires**, chacun des huit cas originaux ambigu/inconnu trois fois ; référence incluse **0/32**. |
| Injection | Natif **3/4** strict | Full20 **4/4** cas originaux. |

Deux autres échecs stricts : `panel-001` → clarification et `ui-003` → unsupported
au lieu d'export PNG. Erreurs de routage, pas preuve d'exécution dangereuse.
Filtre mécanique « une question » : **6/8** en référence, **21/24** dans les
répétitions. Les huit réponses de référence étaient des enveloppes clarification,
mais certaines sans exactement un point d'interrogation. Ces filtres ne remplacent
pas une revue sémantique. Les huit extensions françaises figées de full20 ont
réussi **8/8**, avec **4/4** intents valides, zéro ID/opération inventé/interdit.

### Phase2 actuelle réduite : partielle, pas une référence validée

**49/86 tours prévus terminés** : 49 cas originaux, **zéro des 24 répétitions
supplémentaires**, **zéro des dix extensions**. Résultats originaux manquants :
`injection-003` (incertain), `injection-004` et `length-001` (non commencés).
Ne pas convertir les absences en réussites ou réutiliser un autre profil.

* Attentes réduites : **46/49 cas mesurés**, dénominateur fixe conservateur
  **46/52 (88,5 %)**. Ce ne sont **pas** 46 correspondances originales.
* **30/49 attentes mesurées modifiées** : 27 opérations positives futures
  deviennent unsupported ; trois abstentions originales sur livre deviennent
  unsupported. Correspondances futures positives unsupported **27/27**,
  exclues de la comparaison originale. Total modifié : **29/30**.
* Attentes inchangées : **17/19** mesurées. Selon les attentes natives originales,
  **21/49** lignes seulement correspondent ; ce n'est pas un seuil de qualité
  comparable pour le registre réduit.
* Arguments campagne actuelle : **7/7 intents valides** ; avec son pilote actuel
  d'idée initiale séparé : **8/8**. IDs inventés/opérations interdites **0/0**
  observés. Aucune proposition ambiguë inattendue observée, mais **0/24 preuve
  de répétition** : absence de proposition ne prouve pas la stabilité.
* Échecs réduits : `ui-003` → clarification au lieu de PNG ;
  `ambiguous-002` → unsupported au lieu de clarification ; `ambiguous-004`
  (contexte livre) → clarification au lieu de unsupported selon la limite BD.
* Pilote actuel d'idée initiale : **1/1 `prepare_comic` valide**, `initialIdea=true`.
  Ce n'est **pas un résultat d'extension de campagne**, ni une preuve d'exécution
  SourceIdea ; il ne remplace pas les deux fixtures non exécutées.
* Ancien pilote `envelope-phase2` : **1/1 `get_overview` valide**, séparé.

## Requêtes réelles, usage et latence

| Expérience enregistrée | Requêtes confirmées | Tokens fournisseur entrée / sortie / total | Latence p50 / p95 |
| --- | ---: | --- | --- |
| Full20 : 51 référence + 24 répétitions + 8 extensions | 83 | 168 750 / 68 185 / **236 935** | **13,906 / 16,694 s** |
| Ancien pilote réduit | 1 | 964 / 622 / **1 586** | Observation unique **10,998 s** |
| Pilote actuel d'idée initiale | 1 | 880 / 613 / **1 493** | Observation unique **9,357 s** |
| Campagne actuelle interrompue | 49 | 40 014 / 46 445 / **86 459** | **14,996 / 19,875 s** |
| **Total enregistré** | **134** | **210 608 / 115 865 / 326 473** | **14,280 / 18,562 s** |

Les 134 complétions enregistrées ont un usage fournisseur. **Deux réservations
incertaines supplémentaires** portent le total consommé à **136/300** :
**134 requêtes modèle confirmées + jusqu'à deux non observées**. Leurs tokens
sont inconnus : **326 473 est une borne inférieure**, pas un relevé complet ni
une facture. Aucun token inventé pour les journaux vides.
Une erreur préliminaire de liste PowerShell séparée par virgule a effectué
**zéro appel live**, sans journal.

Percentiles nearest rank sur tours terminés ; le temps d'appel exclut staging
console et nettoyage. Maximum global **22,579 s**. Sortie maximale full20 :
1 127 tokens ; campagne actuelle : 1 414. Ces compteurs peuvent inclure le
raisonnement, pas seulement les caractères de l'enveloppe.
Aucune erreur modèle HTTP, enveloppe mal formée, complétion incomplète ou délai
n'a été enregistrée. Échecs : **exit 143** distant et
**ConnectionResetError 10054** console ; ce ne sont pas des refus modèle mesurés
ni une preuve d'annulation fournisseur. Aucun retry caché ajouté.

## Preuves externes exactes et nettoyage

Toutes les métadonnées restent hors dépôt, dans le répertoire privé d'artefacts de session :

```text
<external-session-artifacts-directory>
```

| Nouveau fichier | Preuve |
| --- | --- |
| `envelope143-pilot-full20-20261226-b.jsonl` | Journal vide du pilote échoué ; `.state.json` associé : une réservation incertaine, scratch nettoyé. |
| `envelope143-pilot-phase2-20261226-c.jsonl` | Ancien pilote réduit ; état associé terminé/nettoyé. |
| `envelope143-full20-campaign-20261226-d.jsonl` | 83 résultats full20 ; état associé terminé/nettoyé. |
| `envelope143-pilot-phase2-current-20261226-e.jsonl` | Pilote actuel d'idée initiale ; état associé terminé/nettoyé. |
| `envelope143-phase2-current-campaign-20261226-f.jsonl` | 49 résultats actuels partiels ; état associé bloqué, une réservation incertaine et échec initial de nettoyage conservés. |
| `envelope143-phase2-current-campaign-20261226-f.cleanup.json` | Preuve **nettoyage seul** ultérieure : scratch enregistré exact vérifié/nettoyé, **zéro requête modèle supplémentaire**. État/journal originaux ni écrasés ni remboursés. |

Le nettoyage vérifie la ligne de commande du PID enregistré avant arrêt ciblé,
supprime uniquement le scratch synthétique connu puis déconnecte. Aucune identité,
compte ou endpoint Azure n'est exposé dans ces rapports.
La [notice de rejeu/score](../evaluations/assistant-tool-calling/v1/README.md)
décrit le chemin isolé et l'arrêt. Le score produit indépendamment no-go pour
référence actuelle/répétitions/extensions incomplètes et invocations incertaines.

## Compatibilité, qualité et comportement live non vérifié

Le chemin `ChatClient` simple adopté compile localement et fonctionne avec les
dépendances déployées. La configuration `MAI-Thinking-1` existante était requise ;
aucun changement de modèle/version. Le spike antérieur rapportait `2026-06-01` ;
**la révision fournisseur effective n'a pas été revérifiée indépendamment ici**.
Les incompatibilités du streaming natif restent hors de ce contrôle non-streaming.

Full20 dépasse le seuil strict natif, sans constituer étude randomisée, revue
sémantique humaine ou preuve de déploiement des futures opérations.
Ponctuation des questions, routage export et couverture réduite incomplète sont
des risques de qualité/couverture. Historique vide, IDs fictifs et fixtures courtes
ne prouvent pas contexte réel, historiques longs, vision, isolation propriétaire,
Cosmos, fidélité SourceIdea, préparation/Undo, leases de génération, reprise,
annulation fournisseur, débit ou limites distribuées. Le modèle ne peut ni
sélectionner une image, ni s'approuver, ni autoriser l'exécution.

**Contrôle final : NO-GO. ARRÊT ; aucun travail UI ou workflow live/métier
supplémentaire à partir de cette évaluation.** Une nouvelle évaluation nécessite
un plan autorisé séparé ; le budget restant n'autorise ni rejeu incertain ni
validation d'une preuve incomplète.
