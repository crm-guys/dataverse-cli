/**
 * Tells whether the user has at least one of the security roles, directly or through a team.
 * Only for the user interface: what someone may do is up to Dataverse.
 * @param names The names of the roles.
 */
export function hasRole(...names: string[]): boolean {
  return Xrm.Utility.getGlobalContext().userSettings.roles.get((role) => names.includes(role.name)).length > 0;
}
