export function onLoad(context: Xrm.ExecutionContext<any, any>) {
  const form = context.getFormContext() as unknown as Form.account.Main.Information;
  form.getAttribute("name").addOnChange(() => nameChanged(form));
  // @ts-expect-error the form has no such column
  form.getAttribute("nam").getValue();
}

async function nameChanged(form: Form.account.Main.Information) {
  const name = form.getAttribute("name").getValue();
  const accounts = await XrmQuery.retrieveMultiple((x) => x.accounts)
    .select((x) => [x.name, x.industrycode])
    .filter((x) => Filter.and(Filter.equals(x.name, name), Filter.equals(x.industrycode, account_industrycode.Retail)))
    .promise();
  const found: string | null | undefined = accounts[0]?.name;
  form.getControl("name").setNotification(found ?? "Not found", "name");
  // @ts-expect-error revenue was not selected
  accounts[0].revenue;
}
