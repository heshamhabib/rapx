#!/bin/sh
# Installs the repo's git hooks (tools/githooks) into this clone's .git/hooks. Run once per clone.
set -e
cd "$(dirname "$0")/.."
hooks=$(git rev-parse --git-path hooks)
mkdir -p "$hooks"
for h in tools/githooks/*; do
	cp "$h" "$hooks/$(basename "$h")"
	chmod +x "$hooks/$(basename "$h")"
	echo "installed $(basename "$h")"
done
