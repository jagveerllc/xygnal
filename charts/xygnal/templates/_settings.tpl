{{- /* This file is a copy: change it in the shared packages' repository (shared/), whose tools/repos.py keeps every copy the same. */ -}}
{{/*
The settings that every app has (docs/shared-settings.md). In values.yaml they are config.<section>.<name>, with the names
the app reads them by, and become <Section>__<Name> for the API and the worker. The app checks them when it starts.
*/}}

{{/* A section, list or value as environment variables. An empty text or null is left out: the app's default applies. */}}
{{- define "xygnal.setting" -}}
{{- if or (kindIs "map" .value) (kindIs "slice" .value) }}
{{- range $key, $child := .value }}
{{- include "xygnal.setting" (dict "name" (printf "%s__%s" $.name ($key | toString | title)) "value" $child) }}
{{- end }}
{{- else if or (kindIs "bool" .value) (kindIs "float64" .value) (kindIs "int64" .value) .value }}
{{- /* Helm reads every number as a float and would write a large one as 1e+08. */}}
{{- $whole := and (kindIs "float64" .value) (eq (.value | int64 | float64) .value) }}
- name: {{ .name }}
  {{- /* Kubernetes reads $(NAME) as another variable. */}}
  value: {{ ternary (.value | int64) .value $whole | toString | replace "$" "$$" | quote }}
{{- end }}
{{- end }}

{{- define "xygnal.settings.sections" -}}
accounts instance branding links navigation features forwardedHeaders outbound rateLimits commerce ai
{{- end }}

{{- define "xygnal.settings.env" -}}
- name: App__PublicUrl
  value: {{ include "xygnal.publicUrl" . | quote }}
{{- range $section := splitList " " (include "xygnal.settings.sections" .) }}
{{- include "xygnal.setting" (dict "name" (title $section) "value" (get $.Values.config $section)) }}
{{- end }}
{{- end }}

{{/* One place for each setting: the app reads extraAppSettings last, and would mix lists from two places. */}}
{{- define "xygnal.settings.validate" -}}
{{- $sections := splitList " " (include "xygnal.settings.sections" . | lower) }}
{{- range $key, $_ := .Values.config.extraAppSettings }}
{{- if has (regexFind "^[a-z]+" ($key | lower)) $sections }}
{{- fail (printf "config.extraAppSettings.%s: set it in config instead" $key) }}
{{- end }}
{{- end }}
{{- range $component, $values := .Values }}
{{- if kindIs "map" $values }}
{{- range $values.extraEnv }}
{{- if has (regexFind "^[a-z]+" (.name | lower)) $sections }}
{{- fail (printf "%s.extraEnv.%s: set it in config instead" $component .name) }}
{{- end }}
{{- end }}
{{- end }}
{{- end }}
{{- end }}
