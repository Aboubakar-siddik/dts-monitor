# workflows

`ci.yml` : compilation et tests .NET sous Windows, contrôles TypeScript sous Linux. Préparé localement en phase 3.5, exécuté après l'envoi du dépôt sur GitHub.

Les tests de catégorie `Poste` (clé dans la puce TPM du poste, HTTPS mutuel avec cette clé) exigent un vrai poste Windows équipé d'un TPM 2.0 : ils sont exclus sur GitHub (machines virtuelles sans TPM accessible) et exécutés sur le poste de développement avec `dotnet test --solution DtsMonitor.slnx`.
