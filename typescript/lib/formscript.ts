// Written by dv typescript generate, which replaces changes to this file.

/** Any form, such as a type in the namespace Form. */
export type AnyForm = Xrm.PageBase<any, any, any, any>;

/** What a model-driven app passes to an event handler. */
export type EventContext = Xrm.ExecutionContext<any, any>;

/**
 * Base class for the script of a form. A new object is created each time the form loads, so its
 * fields never hold values of a record that was open before.
 */
export abstract class FormScript<TForm extends AnyForm> {
  /**
   * @param form The form.
   * @param context The context of the load event.
   */
  constructor(protected readonly form: TForm, protected readonly context: EventContext) {}

  /** Runs when the form has loaded. Register handlers for other events here. */
  protected abstract load(): void | Promise<void>;

  /**
   * Makes an event handler from a method: `this` is the script, and errors go to {@link fail}, also
   * those after an `await`.
   */
  protected handler<TArgs extends unknown[]>(action: (this: this, ...args: TArgs) => void | Promise<void>): (...args: TArgs) => Promise<void> {
    return (...args) => this.run(() => action.apply(this, args));
  }

  /** Receives the errors of the load event and of handlers. Writes them to the console and shows them to the user. */
  protected fail(error: unknown): void {
    console.error(error);
    const message = error instanceof Error ? error.message : String(error);
    void Xrm.Navigation.openErrorDialog({ message });
  }

  private async run(action: () => void | Promise<void>): Promise<void> {
    try {
      await action();
    } catch (error) {
      this.fail(error);
    }
  }
}

/**
 * Makes the function to register for the load event of a form.
 * @param script The class of the form's script.
 * @returns The event handler. Pass the execution context as its first parameter.
 */
export function onLoad<TForm extends AnyForm>(
  script: new (form: TForm, context: EventContext) => FormScript<TForm>
): (context: EventContext) => Promise<void> {
  return (context) => {
    const instance = new script(context.getFormContext() as unknown as TForm, context);
    return instance["run"](() => instance["load"]());
  };
}

/**
 * Tells whether the user has at least one of the security roles, directly or through a team.
 * Only for the user interface: what someone may do is up to Dataverse.
 * @param names The names of the roles.
 */
export function hasRole(...names: string[]): boolean {
  return Xrm.Utility.getGlobalContext().userSettings.roles.get((role) => names.indexOf(role.name) >= 0).length > 0;
}

/**
 * Gives access to the strings of a RESX web resource in the user's language. The script must have
 * the RESX files as dependencies, which `dv webresource deploy` sets.
 * @param webResource The name without language and extension, such as `cts_/strings/account`.
 * @returns A function that gets a string by its key, or the key itself when the string is missing.
 */
export function resourceStrings(webResource: string): (key: string) => string {
  return (key) => Xrm.Utility.getResourceString(webResource, key) ?? key;
}
