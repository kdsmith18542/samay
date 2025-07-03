#!/bin/bash

# Enable database operations in the Samay project
echo "Enabling database operations..."

# Enable database save operations in Commands.fs
sed -i 's|// Database\.saveInteraction context\.Config context\.VectorIndexManager interaction |> ignore // Disabled until Database schema is fixed|Database.saveInteraction context.Config context.VectorIndexManager interaction |> ignore|g' src/Samay.Brain/Commands.fs

# Enable database save operations in LLMProvider.fs
sed -i 's|// Database\.saveInteraction config interaction // Disabled until Database schema is fixed|Database.saveInteraction config interaction|g' src/Samay.Brain/LLMProvider.fs

# Enable project index save operations
sed -i 's|// Database\.saveProjectIndexEntry context\.Config context\.VectorIndexManager entry // Disabled until Database schema is fixed|Database.saveProjectIndexEntry context.Config context.VectorIndexManager entry|g' src/Samay.Brain/Commands.fs

# Enable curated code save operations
sed -i 's|// Database\.saveCuratedCode context\.Config context\.VectorIndexManager curated |> ignore // Disabled until Database schema is fixed|Database.saveCuratedCode context.Config context.VectorIndexManager curated |> ignore|g' src/Samay.Brain/Commands.fs

# Enable other database operations in LLMProvider.fs
sed -i 's|// Database\.saveProjectIndexEntry config vectorIndexManager entry // Disabled until Database schema is fixed|Database.saveProjectIndexEntry config vectorIndexManager entry|g' src/Samay.Brain/LLMProvider.fs
sed -i 's|// Database\.saveCuratedCode config vectorIndexManager curatedEntry // Disabled until Database schema is fixed|Database.saveCuratedCode config vectorIndexManager curatedEntry|g' src/Samay.Brain/LLMProvider.fs
sed -i 's|// Database\.updateInteractionRating config interactionId rating // Disabled until Database schema is fixed|Database.updateInteractionRating config interactionId rating|g' src/Samay.Brain/LLMProvider.fs
sed -i 's|// Database\.saveToCache config key value // Disabled until Database schema is fixed|Database.saveToCache config key value|g' src/Samay.Brain/LLMProvider.fs

echo "Database operations enabled successfully!" 