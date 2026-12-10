{{/* Labels common to every object. */}}
{{- define "asistente.labels" -}}
app.kubernetes.io/name: {{ .Chart.Name }}
app.kubernetes.io/instance: {{ .Release.Name }}
app.kubernetes.io/managed-by: {{ .Release.Service }}
helm.sh/chart: {{ printf "%s-%s" .Chart.Name .Chart.Version | quote }}
{{- end }}

{{/* Image of an application service: asistente.image (dict "root" $ "name" "apiservice"). */}}
{{- define "asistente.image" -}}
{{ printf "%s/%s:%s" .root.Values.global.imageRegistry (index .root.Values.images .name) .root.Values.global.imageTag }}
{{- end }}

{{- define "asistente.secretName" -}}
{{ default "asistente-secrets" .Values.secrets.existingSecret }}
{{- end }}

{{/* Pod settings shared by the application services (see deploy/k8s/app-services.yaml for the reasoning). */}}
{{- define "asistente.podSpec" -}}
automountServiceAccountToken: false
{{- with .Values.global.imagePullSecrets }}
imagePullSecrets: {{ toYaml . | nindent 2 }}
{{- end }}
securityContext:
  runAsNonRoot: true
  seccompProfile: { type: RuntimeDefault }
{{- end }}

{{- define "asistente.containerSecurity" -}}
securityContext:
  allowPrivilegeEscalation: false
  capabilities: { drop: [ALL] }
{{- end }}

{{- define "asistente.envFrom" -}}
envFrom:
  - configMapRef: { name: asistente-config }
  - secretRef: { name: {{ include "asistente.secretName" . }} }
{{- end }}
