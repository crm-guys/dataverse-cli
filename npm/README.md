# @crm-guys/dataverse-webresources

What form scripts for model-driven apps need besides their own code: XrmQuery for Web API 9.2, the types of the Client API, and a small base class for form scripts. It goes with [`dv`](https://github.com/crm-guys/dataverse-cli), which generates types for your tables and forms (`dv typescript generate`) and deploys the scripts (`dv webresource deploy`).

```powershell
npm install --save-dev @crm-guys/dataverse-webresources
```

## A form script

```ts
import { FormScript, hasRole, onLoad as formOnLoad, resourceStrings } from "@crm-guys/dataverse-webresources";
import "@crm-guys/dataverse-webresources/xrmquery";

const text = resourceStrings("cts_/strings/account");

class AccountForm extends FormScript<Form.account.Main.Information> {
  protected load() {
    this.form.getAttribute("name").addOnChange(this.handler(this.nameChanged));
    this.form.data.entity.addOnSave(this.handler(this.save));
  }

  private async nameChanged() {
    const name = this.form.getAttribute("name").getValue();
    const others = await XrmQuery.retrieveMultiple((x) => x.accounts)
      .select((x) => [x.name])
      .filter((x) => Filter.equals(x.name, name))
      .promise();
    if (others.length > 0) this.form.getControl("name").setNotification(text("exists"), "name");
  }

  private save(context?: Xrm.SaveEventContext<any>) {
    if (!hasRole("Salesperson")) context?.getEventArgs().preventDefault();
  }
}

export const onLoad = formOnLoad(AccountForm);
```

Bundle the script so that its exports are in a global variable, for example with esbuild (`--format=iife --global-name=account`), and register `account.onLoad` for the load event of the form with **Pass execution context as first parameter**.

- `FormScript` holds the form and the context of the load event. `handler` makes an event handler from a method: `this` is the script, and errors go to `fail`, which shows them to the user. Override `fail` to report them another way.
- `hasRole` tells whether the user has one of the security roles. It is for the user interface only.
- `resourceStrings` reads the strings of a RESX web resource in the user's language. The script must have the RESX files as dependencies, which `dv webresource deploy` sets.

## XrmQuery

`import "@crm-guys/dataverse-webresources/xrmquery"` makes `XrmQuery` and `Filter` available everywhere in the bundle. Several bundles on a form can each bring their own copy.

Scripts that are not bundled use the globals of a web resource instead. Deploy `node_modules/@crm-guys/dataverse-webresources/dist/xrmquery.min.js` and add it to the form before your scripts:

```json
{ "uniquename": "cts_/lib/xrmquery.js", "file": "node_modules/@crm-guys/dataverse-webresources/dist/xrmquery.min.js" }
```

XrmQuery always uses Web API 9.2; `setApiVersion` of the original does not exist here. Its [documentation](https://github.com/context-and-oss/XrmDefinitelyTyped/wiki) applies otherwise.

## Types

`dv typescript generate` writes the types of the Client API and of XrmQuery next to the generated ones, so a project needs this package only for the code above. To take them from the package instead, set `"statictypes": false` in the section `typescript` of `dv_sync.json` and add the package to `tsconfig.json`:

```json
{ "compilerOptions": { "types": ["@crm-guys/dataverse-webresources"] } }
```

The generated types build on these, so use the same version of the package and of `dv`.

## License

MIT. XrmQuery and the types of the Client API come from [XrmDefinitelyTyped](https://github.com/context-and-oss/XrmDefinitelyTyped), see [NOTICE.md](https://github.com/crm-guys/dataverse-cli/blob/main/npm/NOTICE.md).
