# Identity provider (OpenID Connect)

The API accepts bearer tokens from any OpenID Connect provider (Auth0, Keycloak, Entra ID, a municipality's own
provider behind Keycloak...). It validates the signature and issuer against the provider's discovery document and reads
two claims: the **tenant** (which municipality or public body the user belongs to) and the **roles**.

## Settings

| Key | Meaning | Fallback |
|---|---|---|
| `Oidc:Authority` | Issuer URL, e.g. `https://id.example.org/realms/asistente` | `https://{Auth0:Domain}/` |
| `Oidc:Audience` | Audience (`aud`) the API requires | `Auth0:Audience` |
| `Oidc:TenantClaim` | Claim with the tenant id | `org_id` |
| `Oidc:RolesClaim` | Top-level claim with the roles | `{Auth0:CustomClaimsNamespace}/roles` |
| `Oidc:ClientId` | Public client the SPA uses (returned by `GET /api/config/oidc`) | `Auth0:ClientId` |

A deployment configured only with the `Auth0:*` keys keeps working unchanged. In environment variables the separator is
`__` (`Oidc__Authority`). `GET /api/config/oidc` returns `{authority, clientId, audience, tenantClaim}` and no secret.

## What the provider must put in the token

- **`sub`**: a stable user id. It is stored per user and tenant.
- **The tenant claim** (default `org_id`): one value per municipality or public body. Without it the request is
  rejected, so users of different tenants never see each other's data. Auth0 Organizations emit `org_id`; with Keycloak 26
  Organizations add a *Hardcoded claim* or *User Attribute* mapper that writes the organization id to a top-level claim
  and point `Oidc:TenantClaim` at it.
- **The roles claim**, as a top-level string or array claim with the values `admin-plataforma` and
  `admin-organizacion` (case-insensitive). Keycloak keeps roles nested in `realm_access.roles`, which the API does not
  read: add a *User Realm Role* mapper with token claim name `roles` and *Multivalued* on, and set `Oidc:RolesClaim=roles`.
- **`aud`** equal to `Oidc:Audience` (in Keycloak, an *Audience* mapper on the client).
- **`name`** (optional): the display name of a new profile.

## A municipality's own provider

Do not point the API at each municipality's provider. Use one Keycloak and connect each municipality to it by identity
federation (their Entra ID, SAML, LDAP or Cl@ve): the API sees a single issuer and Keycloak maps each federated
municipality to its tenant claim. Validating tokens from several issuers directly would need per-tenant provider
settings and issuer checks that the API does not have.

## Status

- Backend: done. The authority, audience, tenant claim and roles claim are configurable.
- Single page application: still uses the Auth0 SDK (`@auth0/auth0-angular`). Replacing it with a generic OIDC client
  is the next step; until then the UI only signs in against Auth0.
- Database: the user id column is named `Auth0UserId` but holds the `sub` of any provider. With a single issuer that
  is enough; identities from several issuers would need `(issuer, sub)`.
