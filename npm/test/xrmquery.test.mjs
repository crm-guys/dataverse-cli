import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { test } from "node:test";
import vm from "node:vm";

const client = "https://contoso.crm4.dynamics.com";
globalThis.Xrm = { Utility: { getGlobalContext: () => ({ getClientUrl: () => client }) } };
await import("@crm-guys/dataverse-webresources/xrmquery");

class FakeRequest {
  static sent = [];
  headers = {};
  open(method, url) {
    Object.assign(this, { method, url });
  }
  setRequestHeader(name, value) {
    this.headers[name] = value;
  }
  send(body) {
    this.body = body;
    FakeRequest.sent.push(this);
    queueMicrotask(() => {
      Object.assign(this, { readyState: 4, status: 200, response: FakeRequest.answer });
      this.onreadystatechange.call(this);
    });
  }
}
globalThis.XMLHttpRequest = FakeRequest;

test("queries go to Web API 9.2", async () => {
  FakeRequest.answer = JSON.stringify({ value: [{ name: "Contoso", _ownerid_value: "1" }] });

  const accounts = await XrmQuery.retrieveMultiple((x) => x.accounts)
    .select((x) => [x.name, x.ownerid_guid])
    .filter((x) => Filter.and(Filter.equals(x.name, "A & B"), Filter.greaterThan(x.revenue, 5)))
    .orderAsc((x) => x.name)
    .top(3)
    .promise();

  assert.equal(
    FakeRequest.sent.at(-1).url,
    `${client}/api/data/v9.2/accounts?$select=name,_ownerid_value&$filter=(name%20eq%20'A%20%26%20B'%20and%20revenue%20gt%205)&$orderby=name%20asc&$top=3`,
  );
  assert.deepEqual(accounts, [{ name: "Contoso", ownerid_guid: "1" }]);
});

test("the first record is null when there is none", async () => {
  FakeRequest.answer = JSON.stringify({ value: [] });

  assert.equal(await XrmQuery.retrieveMultiple((x) => x.accounts).promiseFirst(), null);
});

test("the version of the Web API cannot be changed", () => assert.equal(XrmQuery.setApiVersion, undefined));

test("lists of values use the query functions of 9.x", () =>
  assert.equal(
    XrmQuery.retrieveMultiple((x) => x.accounts).filter((x) => Filter.$in(x.name, ["A", "B"])).getQueryString(),
    "accounts?$filter=Microsoft.Dynamics.CRM.In(PropertyName='name',PropertyValues=['A','B'])",
  ));

for (const file of ["xrmquery.js", "xrmquery.min.js"]) {
  test(`${file} sets the globals without a module loader`, () => {
    const context = vm.createContext({});
    vm.runInContext(readFileSync(new URL(`../dist/${file}`, import.meta.url), "utf8"), context);
    assert.equal(vm.runInContext("typeof XrmQuery.retrieve + typeof Filter.equals + typeof XQW", context), "functionfunctionobject");
  });
}

test("CommonJS can load both entry points", () => {
  const require = createRequire(import.meta.url);
  require("@crm-guys/dataverse-webresources/xrmquery");
  assert.equal(typeof require("@crm-guys/dataverse-webresources").onLoad, "function");
});
