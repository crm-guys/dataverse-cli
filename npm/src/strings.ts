/**
 * Gives access to the strings of a RESX web resource in the user's language. The script must have
 * the RESX files as dependencies, which `dv webresource deploy` sets.
 * @param webResource The name without language and extension, such as `cts_/strings/account`.
 * @returns A function that gets a string by its key, or the key itself when the string is missing.
 */
export function resourceStrings(webResource: string): (key: string) => string {
  return (key) => Xrm.Utility.getResourceString(webResource, key) ?? key;
}
