type Claims = Record<string, unknown> | null | undefined;

/** Roles of the user, lower-cased (the claim may be a string or an array). */
export function rolesFromClaims(claims: Claims, rolesClaim: string): string[] {
  const value = claims?.[rolesClaim];
  const roles = Array.isArray(value) ? value : value ? [value] : [];
  return roles.filter((r): r is string => typeof r === 'string').map(r => r.toLowerCase());
}

/** Ids of the organizations the user belongs to (the claim holds ids or { id } objects). */
export function organizationsFromClaims(claims: Claims, organizationsClaim: string): string[] {
  if (!organizationsClaim) return [];
  const value = claims?.[organizationsClaim];
  if (!Array.isArray(value)) return [];
  return value
    .map(org => (typeof org === 'string' ? org : (org as { id?: unknown })?.id))
    .filter((id): id is string => typeof id === 'string' && id.length > 0);
}
