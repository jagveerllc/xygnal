#!/usr/bin/env bash
# What Xygnal's chart must do: the checks that every app has (checks.sh), then its own.
# shellcheck source=charts/xygnal/ci/checks.sh
. "$(dirname "${BASH_SOURCE[0]}")/checks.sh"

echo "# Xygnal's own"

expect_has "there is one worker at a time" "$(deployment worker)" "type: Recreate"

# The API, scheduler and migration Job must all respect a smaller hosted connection pool.
limited=$(render -f "$ci/hosted-values.yaml" --set externalDatabase.maxPoolSize=2)
for component in backend worker migrate; do
  kind=Deployment
  if [[ $component == migrate ]]; then kind=Job; fi
  pool=$(doc "$kind" "t-$app-$component" <<<"$limited" | awk '/- name: Database__MaxPoolSize$/ { getline; print $2 }')
  expect_same "$component uses the configured pool size" '"2"' "$pool"
done

expect_has "the API's description is public" "$via_ingress" "/openapi/v1.json exact backend"
expect_has "research can be sold on its own" "$(setting Commerce__Resources__Research --set config.commerce.resources.research=studio)" 'value: "studio"'

research=(-f "$ci/research-values.yaml")
expect_has "research asks Vertex AI as the pods' own identity, within its limits" "$(deployment worker "${research[@]}")" \
  'value: "vertex"' "name: Ai__ProjectId" "name: Ai__MatchPosts" "name: Ai__ProviderLimitsVerified" "name: Ai__DailyRequests" 'value: "400"' \
  "name: Ai__TokenPricePerMillionUsd" "name: Ai__QueryPriceUsd" 'value: "0.014"'
expect_refused "a limit has one place" "config.extraAppSettings.Ai: set it in config instead" "${research[@]}" --set config.extraAppSettings.Ai.DailyRequests=1
expect_refused "posts are matched by a model" "config.ai.matchPosts needs config.ai.provider" --set config.ai.matchPosts=true

finish
