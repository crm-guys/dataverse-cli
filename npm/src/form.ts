/** Any form, such as a type that `dv typescript generate` writes. */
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
  constructor(
    protected readonly form: TForm,
    protected readonly context: EventContext,
  ) {}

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
  script: new (form: TForm, context: EventContext) => FormScript<TForm>,
): (context: EventContext) => Promise<void> {
  return (context) => {
    const instance = new script(context.getFormContext() as unknown as TForm, context);
    return instance["run"](() => instance["load"]());
  };
}
