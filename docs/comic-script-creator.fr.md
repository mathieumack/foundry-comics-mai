# Créateur de scénarios de BD

[English](comic-script-creator.md)

Dans l’onglet **Histoire** d’un projet de BD, ouvrez ou créez un scénario. Renseignez l’idée, le public, le ton et le format. Vous pouvez aussi sélectionner les personnages du projet à inclure. **Proposer un scénario** génère une seule proposition. Seule l’action **Demander deux variantes** en demande deux de plus ; la première proposition reste disponible pour la comparaison.

Consultez la promesse narrative, la fin et la séquence des actions visibles de chaque proposition. **Remplacer le brouillon par cette proposition** remplace explicitement le brouillon dans l’éditeur, sans modifier le scénario enregistré. Modifiez la proposition choisie, puis cliquez sur **Enregistrer le scénario** pour créer la prochaine révision du projet. Les propositions non retenues sont temporaires. Modifier le brief ou la sélection de personnages, recharger ou enregistrer efface les aperçus. Un échec de génération laisse intacts le brouillon en cours et le scénario enregistré. Le mode libre, les consignes du storyboard et la génération d’images ne changent pas.

## Requête et validation

La route authentifiée `POST /api/projects/{projectId}/comic-script/proposals` vérifie la révision du scénario et utilise le brief, les identifiants et noms des personnages sélectionnés, et le contexte du projet s’il existe. Elle ne transmet au modèle ni images de référence ni identifiants de propriétaire. Pour demander deux variantes, renseignez `alternativeTo` avec la promesse narrative et la fin de la proposition principale. La réponse contient exactement un ou deux brouillons conformes au contrat existant, avec la révision indiquée dans la requête ; la génération des propositions n’enregistre rien.

L’API exige une promesse narrative, une fin et une action visible dans chaque case. Elle vérifie le nombre de cases exigé par le format (3, 5, 6 ou 1 à 8 en mode personnalisé), la structure et les références aux personnages sélectionnés. Elle demande au modèle de montrer un dénouement adapté à la longueur ; les contrôles structurels ne jugent pas la qualité du récit. Une réponse invalide peut déclencher une unique correction de format. Une défaillance du fournisseur ou un rejet de sécurité interrompt la requête sans correction. Seule la route d’enregistrement existante conserve un brouillon : elle vérifie de nouveau la révision, le jeton de concurrence du projet et les identifiants de personnages en vigueur pour ne pas écraser une modification concurrente.
