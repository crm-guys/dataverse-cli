import { FormScript, hasRole, onLoad as formOnLoad, resourceStrings } from "@crm-guys/dataverse-webresources";
import "@crm-guys/dataverse-webresources/xrmquery";

const text = resourceStrings("cts_/strings/account");

class AccountForm extends FormScript<Form.account.Main.Information> {
  protected async load() {
    this.form.getAttribute("name").addOnChange(this.handler(this.nameChanged));
    this.form.data.entity.addOnSave(this.handler(this.save));
    // @ts-expect-error the form has no such column
    this.form.getAttribute("nam").getValue();
  }

  private async nameChanged() {
    const name = this.form.getAttribute("name").getValue();
    const accounts = await XrmQuery.retrieveMultiple((x) => x.accounts)
      .select((x) => [x.name, x.industrycode])
      .filter((x) => Filter.and(Filter.equals(x.name, name), Filter.equals(x.industrycode, account_industrycode.Retail)))
      .promise();
    const found: string | null | undefined = accounts[0]?.name;
    this.form.getControl("name").setNotification(found ?? text("missing"), "name");
    // @ts-expect-error revenue was not selected
    accounts[0].revenue;
  }

  private save(context?: Xrm.SaveEventContext<any>) {
    if (!hasRole("Salesperson")) context?.getEventArgs().preventDefault();
  }
}

export const onLoad = formOnLoad(AccountForm);
