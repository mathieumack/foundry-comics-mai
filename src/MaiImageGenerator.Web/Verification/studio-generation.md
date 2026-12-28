# Studio generation UI verification

The Studio is the default workspace for comics and books; the classic forms are retired
(old links redirect to the Studio). Generation requests create paid proposals only. The author confirms the exact image count
and revisions before the API approves the storyboard and dispatches work. Panel batches
pause between terminal attempts; **Continue the consented batch** is an explicit action,
including after reload. GET refreshes never advance a batch.

After an author confirms a new board, the canvas follows only that proposal's exact
generation ID once a confirmed, correlated board is observed, including by GET after a lost
response. It cancels the previous artwork refresh and clears the previous board's image
cache; it never chooses a different board merely because it is newer. A subsequent explicit
board selection is respected.

Reformulation drafts belong to each board and panel in component memory. Switching boards,
refreshing, proposing another case, or following a confirmed board preserves them. Proposing
does not clear even the submitted draft; clear its textarea explicitly to remove it. Drafts
on hidden boards also activate the existing navigation guard. Accepted route changes discard
them; no browser storage is used.

The persistent generation history includes proposals made outside conversation turns.
Stale proposals require refresh and a new proposal. Uncertain dispatches offer verification,
not resend. Reserved calls/attempts are limits, not billing; completion is not editorial
approval. Unknown budgets are displayed as unknown.

Apply-and-regenerate applies and verifies the saved change, then prepares the same separate
confirmation. Only unambiguous mapped script-panel edits can propose panel work; visual or
layout changes propose a whole new board. No paid work starts automatically.

Candidate previews download independently through the authenticated client. Successful
images remain visible during other downloads or failures. Keep/restore buttons alone call
the selection endpoint. A lost selection response retains its command ID in memory and
verifies by GET; it never automatically resends or replaces that ID. A browser reload restores
the server selection, not client-side command memory. No tokens or project content are stored
in browser storage.

Run the deterministic mocked rendering checks:

```powershell
dotnet test tests/MaiImageGenerator.Tests/MaiImageGenerator.Main.Tests.csproj --no-restore -c Release --filter FullyQualifiedName~StudioGenerationRenderingTests
```

These checks cover proposal-only behavior, author confirmation, stale/uncertain states,
explicit continuation, selection/restore and lost responses, apply-and-regenerate,
independent image progress, journal failure, and the single polite announcement region.
They also cover exact board correlation, cancellation/cache reset, delayed correlation after
a lost confirmation, scoped reformulation drafts, and navigation consent.
They do not prove browser focus/keyboard behavior, live Entra, Service Bus, models, or
end-to-end generation. No app session or paid service is required.

---

# Vérification de la génération dans le Studio

Le Studio est l'espace par défaut des BD et des livres ; les formulaires classiques sont retirés
(les anciens liens redirigent vers le Studio). Les demandes créent uniquement des propositions payantes. L'auteur confirme le nombre
exact d'images et les révisions avant l'approbation du storyboard et l'envoi par l'API.
Les lots de cases s'arrêtent entre les tentatives terminées ; **Continuer le lot déjà
consenti** est une action explicite, y compris après rechargement. Une lecture GET ne
fait jamais avancer le lot.

Après la confirmation d'une nouvelle planche par l'auteur, le canevas suit uniquement
l'identifiant exact de génération de cette proposition, après observation d'une planche
confirmée et corrélée, y compris par GET après une réponse perdue. L'ancien suivi des images
est annulé et son cache effacé ; une autre planche n'est jamais choisie simplement parce
qu'elle est plus récente. Un choix explicite ultérieur de planche reste respecté.

Les brouillons de reformulation sont conservés en mémoire par planche et par case. Changer
de planche, actualiser, proposer une autre case ou suivre une planche confirmée les préserve.
Proposer n'efface même pas le brouillon soumis ; effacez explicitement son texte pour le
retirer. Les brouillons des planches non affichées activent aussi la protection de navigation
existante. Un changement de route accepté les abandonne ; aucun stockage navigateur
n'est utilisé.

L'historique persistant inclut les propositions créées hors conversation. Une proposition
obsolète exige une actualisation et une nouvelle proposition. Un envoi incertain propose
une vérification, jamais un renvoi. Les réservations sont des limites, pas une facture ;
la fin technique n'est pas une approbation éditoriale. Un budget inconnu reste affiché inconnu.

Appliquer et régénérer applique et vérifie la retouche sauvegardée, puis prépare la même
confirmation séparée. Seules les retouches de cases du scénario reliées sans ambiguïté
peuvent proposer des tentatives de cases ; les changements visuels ou de disposition
proposent une planche entière. Aucun travail payant ne démarre automatiquement.

Les aperçus candidats sont téléchargés indépendamment via le client authentifié. Les
réussites restent visibles pendant les autres chargements ou erreurs. Seuls les boutons
Conserver/Restaurer appellent la sélection. Une réponse perdue conserve l'identifiant de
commande en mémoire et vérifie par GET ; aucun renvoi ni remplacement automatique de cet
identifiant. Un rechargement restaure la sélection serveur, pas la mémoire des commandes
du navigateur. Aucun jeton ni contenu du projet n'est stocké dans le stockage navigateur.

La commande ci-dessus exécute les tests de rendu déterministes avec HTTP simulé :
propositions, confirmation, états obsolètes/incertains, continuation explicite, sélection
et restauration avec réponses perdues, application puis proposition, progression indépendante,
échec du journal et région d'annonce polie unique. Ces tests ne prouvent pas le focus ou le
clavier dans un navigateur, Entra, Service Bus, les modèles ou le parcours réel de bout en
bout. Aucune session applicative ni service payant n'est nécessaire.
Ils couvrent aussi la corrélation exacte de la planche, l'annulation et le nettoyage du
cache, la corrélation tardive après une confirmation perdue, les brouillons par planche et
case, et le consentement avant navigation.
