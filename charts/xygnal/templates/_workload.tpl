{{- /* This file is a copy: change it in the shared packages' repository (shared/), whose tools/repos.py keeps every copy the same. */ -}}
{{/*
A component's Deployment. Usage:
  include "xygnal.deployment" (dict "root" $ "component" "worker" "values" .Values.worker "env" (include "..." .) ...)

  component        its name after the release's, its container's name and its label
  values           the component's values: replicaCount, resources, probes, extraEnv and so on
  env              its environment
  image            the image's name, unless it is xygnal-<component>, and "imageValues" whose image it is, unless its own
  backend          true for the backend's image: with the files of /app/config, and a restart when they change
  secret           true for a restart when the chart's Secret changes, as with "backend"
  serviceAccount   the ServiceAccount's name, unless it is the namespace's own, and "token" true to mount its token
  strategy         unless values.strategy says it. Without either, a new pod starts before an old one stops
  gracePeriod      terminationGracePeriodSeconds, unless values has it
  ports            ports besides http (8080), and "writable" folders besides /tmp, by the name of the volume
  initContainers   containers before the ones of values.initContainers
*/}}
{{- define "xygnal.deployment" -}}
{{- $root := .root }}
{{- $v := .values }}
{{- $labels := dict "root" $root "component" .component }}
{{- $image := .image | default (printf "xygnal-%s" .component) }}
{{- $annotations := deepCopy ($v.podAnnotations | default dict) }}
{{- if .backend }}
{{- $_ := set $annotations "checksum/config" (include "xygnal.configFiles" $root | sha256sum) }}
{{- end }}
{{- if and (or .backend .secret) (not $root.Values.secrets.existingSecret) }}
{{- $_ := set $annotations "checksum/secret" (omit $root.Values.secrets "existingSecret" | toJson | sha256sum) }}
{{- end }}
apiVersion: apps/v1
kind: Deployment
metadata:
  name: {{ include "xygnal.componentName" (list $root .component) }}
  labels:
    {{- include "xygnal.componentLabels" $labels | nindent 4 }}
spec:
  {{- /* Without a count, a HorizontalPodAutoscaler of yours (extraObjects) says it. */}}
  {{- with $v.replicaCount }}
  replicas: {{ . }}
  {{- end }}
  {{- with $v.minReadySeconds }}
  minReadySeconds: {{ . }}
  {{- end }}
  revisionHistoryLimit: 5
  strategy:
    {{- $v.strategy | default .strategy | default (dict "type" "RollingUpdate" "rollingUpdate" (dict "maxSurge" 1 "maxUnavailable" 0)) | toYaml | nindent 4 }}
  selector:
    matchLabels:
      {{- include "xygnal.componentSelectorLabels" $labels | nindent 6 }}
  template:
    metadata:
      labels:
        {{- include "xygnal.componentLabels" $labels | nindent 8 }}
        {{- with $v.podLabels }}
        {{- toYaml . | nindent 8 }}
        {{- end }}
      {{- with $annotations }}
      annotations:
        {{- toYaml . | nindent 8 }}
      {{- end }}
    spec:
      {{- with .serviceAccount }}
      serviceAccountName: {{ . }}
      {{- else }}
      {{- /* Said in both fields: the API server keeps an account that is only left out, also once the chart has deleted it. */}}
      serviceAccountName: ""
      serviceAccount: ""
      {{- end }}
      automountServiceAccountToken: {{ .token | default false }}
      enableServiceLinks: false
      {{- with $v.terminationGracePeriodSeconds | default .gracePeriod }}
      terminationGracePeriodSeconds: {{ . }}
      {{- end }}
      {{- include "xygnal.imagePullSecrets" $root | nindent 6 }}
      {{- with $v.priorityClassName }}
      priorityClassName: {{ . }}
      {{- end }}
      securityContext:
        {{- toYaml $root.Values.podSecurityContext | nindent 8 }}
      {{- if or .initContainers $v.initContainers }}
      initContainers:
        {{- with .initContainers }}
        {{- . | trim | nindent 8 }}
        {{- end }}
        {{- with $v.initContainers }}
        {{- tpl (toYaml .) $root | nindent 8 }}
        {{- end }}
      {{- end }}
      containers:
        - name: {{ .component }}
          image: {{ include "xygnal.image" (dict "root" $root "name" $image "image" (.imageValues | default $v.image)) }}
          imagePullPolicy: {{ $root.Values.image.pullPolicy }}
          securityContext:
            {{- toYaml $root.Values.containerSecurityContext | nindent 12 }}
          ports:
            - name: http
              containerPort: 8080
              protocol: TCP
            {{- with .ports }}
            {{- toYaml . | nindent 12 }}
            {{- end }}
          env:
            {{- .env | trim | nindent 12 }}
            {{- with $v.extraEnv }}
            {{- tpl (toYaml .) $root | nindent 12 }}
            {{- end }}
          {{- with $v.extraEnvFrom }}
          envFrom:
            {{- tpl (toYaml .) $root | nindent 12 }}
          {{- end }}
          {{- range $probe := list "startupProbe" "livenessProbe" "readinessProbe" }}
          {{- with index $v $probe }}
          {{ $probe }}:
            {{- toYaml . | nindent 12 }}
          {{- end }}
          {{- end }}
          {{- if and $v.shutdownDelaySeconds (semverCompare ">=1.30.0-0" $root.Capabilities.KubeVersion.Version) }}
          # Keeps serving while the load balancer stops sending this pod requests (shutdownDelaySeconds).
          lifecycle:
            preStop:
              sleep:
                seconds: {{ $v.shutdownDelaySeconds }}
          {{- end }}
          resources:
            {{- toYaml $v.resources | nindent 12 }}
          volumeMounts:
            - name: tmp
              mountPath: /tmp
            {{- if .backend }}
            - name: config
              mountPath: /app/config
              readOnly: true
            {{- end }}
            {{- range $name, $path := .writable }}
            - name: {{ $name }}
              mountPath: {{ $path }}
            {{- end }}
            {{- with $v.extraVolumeMounts }}
            {{- toYaml . | nindent 12 }}
            {{- end }}
        {{- with $v.extraContainers }}
        {{- tpl (toYaml .) $root | nindent 8 }}
        {{- end }}
      volumes:
        - name: tmp
          {{- /* A pod that writes more than that is replaced, and doesn't fill the machine's disk. */}}
          {{- with $v.tmpSizeLimit }}
          emptyDir:
            sizeLimit: {{ . }}
          {{- else }}
          emptyDir: {}
          {{- end }}
        {{- if .backend }}
        - name: config
          configMap:
            name: {{ include "xygnal.fullname" $root }}
        {{- end }}
        {{- range $name, $path := .writable }}
        - name: {{ $name }}
          emptyDir: {}
        {{- end }}
        {{- with $v.extraVolumes }}
        {{- toYaml . | nindent 8 }}
        {{- end }}
      {{- range $where := list "nodeSelector" "affinity" "tolerations" }}
      {{- with index $v $where }}
      {{ $where }}:
        {{- toYaml . | nindent 8 }}
      {{- end }}
      {{- end }}
      {{- with $v.topologySpreadConstraints }}
      topologySpreadConstraints:
        {{- tpl (toYaml .) $root | nindent 8 }}
      {{- end }}
{{- end }}

{{/* The backend's image as the API or a worker. Usage: include "xygnal.backend" (dict "root" $ "component" "worker" "role" "worker"
"values" .Values.worker), with "serviceAccount" and "token" when they aren't the API's. */}}
{{- define "xygnal.backend" -}}
{{- $root := .root }}
{{- $given := dict "image" "xygnal-backend" "imageValues" $root.Values.backend.image "backend" true
  "serviceAccount" (include "xygnal.serviceAccountName" $root) "env" (include "xygnal.backend.env" .)
  "initContainers" (include "xygnal.backend.wait" .) }}
{{- include "xygnal.deployment" (merge . $given) }}
{{- end }}

{{/* The API waits for the bundled PostgreSQL, and a worker for the API that migrates the database. */}}
{{- define "xygnal.backend.wait" -}}
{{- $root := .root }}
{{- $api := eq .role "api" }}
{{- if ternary $root.Values.postgresql.enabled (eq (include "xygnal.migrateMode" $root) "startup") $api }}
- name: {{ $api | ternary "wait-for-database" "wait-for-api" }}
  image: {{ include "xygnal.image" (dict "root" $root "name" "xygnal-backend" "image" $root.Values.backend.image) }}
  imagePullPolicy: {{ $root.Values.image.pullPolicy }}
  securityContext:
    {{- toYaml $root.Values.containerSecurityContext | nindent 4 }}
  {{- if $api }}
  command: ["bash", "-c"]
  args:
    - |
      # PostgreSQL opens its port once the first start has set it up.
      until (exec 3<>"/dev/tcp/{{ include "xygnal.database.bundledHost" $root }}/5432") 2>/dev/null; do sleep 2; done
  {{- else }}
  args: ["--wait-for-api", "{{ include "xygnal.serviceUrl" (list $root "backend" $root.Values.backend.service.port) }}/health/ready"]
  {{- end }}
  resources:
    requests:
      cpu: 10m
      memory: 16Mi
    limits:
      memory: 64Mi
{{- end }}
{{- end }}

{{/* A component's Service. Usage: include "xygnal.service" (dict "root" $ "component" "backend" "values" .Values.backend.service) */}}
{{- define "xygnal.service" -}}
{{- $labels := dict "root" .root "component" .component }}
apiVersion: v1
kind: Service
metadata:
  name: {{ include "xygnal.componentName" (list .root .component) }}
  labels:
    {{- include "xygnal.componentLabels" $labels | nindent 4 }}
  {{- with .values.annotations }}
  annotations:
    {{- toYaml . | nindent 4 }}
  {{- end }}
spec:
  type: {{ .values.type }}
  ports:
    - name: {{ .values.portName | default "http" }}
      port: {{ .values.port }}
      targetPort: {{ .values.portName | default "http" }}
      protocol: TCP
  selector:
    {{- include "xygnal.componentSelectorLabels" $labels | nindent 4 }}
{{- end }}

{{/* A ServiceAccount. Usage: include "xygnal.serviceAccount" (dict "root" $ "component" "backend" "name" $name "annotations" $annotations) */}}
{{- define "xygnal.serviceAccount" -}}
apiVersion: v1
kind: ServiceAccount
metadata:
  name: {{ .name }}
  {{- with .namespace }}
  namespace: {{ . }}
  {{- end }}
  labels:
    {{- include "xygnal.componentLabels" (dict "root" .root "component" .component) | nindent 4 }}
  {{- with .annotations }}
  annotations:
    {{- toYaml . | nindent 4 }}
  {{- end }}
# The pods that need the token say so themselves.
automountServiceAccountToken: false
{{- end }}

{{/* ---- Network policies ---- */}}

{{/* Pods of this release. Usage: include "xygnal.networkPolicy.peer" (list $ "backend") */}}
{{- define "xygnal.networkPolicy.peer" -}}
- podSelector:
    matchLabels:
      {{- include "xygnal.componentSelectorLabels" (dict "root" (index . 0) "component" (index . 1)) | nindent 6 }}
{{- end }}

{{/* DNS, wherever the cluster's resolver runs: its pods, a cache on the node (169.254.20.10) or the cloud's own. */}}
{{- define "xygnal.networkPolicy.dns" -}}
- ports:
    - protocol: UDP
      port: 53
    - protocol: TCP
      port: 53
{{- end }}

{{/*
Every address but what only the machine itself should ask: the link-local ones, where most clouds have the metadata server that
hands out its credentials, and the addresses that Azure, Alibaba Cloud, AWS and Google Cloud have for that elsewhere.
*/}}
{{- define "xygnal.networkPolicy.anywhere" -}}
- ipBlock:
    cidr: 0.0.0.0/0
    except:
      - 169.254.0.0/16
      - 168.63.129.16/32
      - 100.100.100.200/32
- ipBlock:
    cidr: ::/0
    except:
      - fe80::/10
      - fd00:ec2::254/128
      - fd20:ce::254/128
{{- end }}

{{/* Usage: include "xygnal.networkPolicy.head" (list $ "backend-egress") */}}
{{- define "xygnal.networkPolicy.head" -}}
apiVersion: networking.k8s.io/v1
kind: NetworkPolicy
metadata:
  name: {{ include "xygnal.componentName" . }}
  labels:
    {{- include "xygnal.labels" (index . 0) | nindent 4 }}
{{- end }}
