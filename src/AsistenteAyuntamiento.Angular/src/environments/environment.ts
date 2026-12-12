export const environment = {
  production: true,
  auth0: {
    // domain, clientId and audience are loaded at runtime from /api/config/auth0 (AUTH_RUNTIME_CONFIG)
    customClaimsNamespace: 'https://asistente.antoniobermudez.dev'
  },
  apiBaseUrl: '',
  // Minutes without interaction before the session is closed (InactivityService).
  sessionTimeoutMinutes: 30,
  // Days the server keeps the conversations (Chat:RetentionDays in the API); only used for the notice in the chat.
  chatRetentionDays: 15,
  enableArenaModeByDefault: false
};
