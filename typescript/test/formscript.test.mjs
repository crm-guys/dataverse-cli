import assert from "node:assert/strict";
import { beforeEach, test } from "node:test";
import { fileURLToPath } from "node:url";
import { build } from "esbuild";

const { outputFiles } = await build({
  entryPoints: [fileURLToPath(new URL("../lib/formscript.ts", import.meta.url))],
  format: "esm",
  write: false,
});
const { FormScript, hasRole, onLoad, resourceStrings } = await import(`data:text/javascript;base64,${Buffer.from(outputFiles[0].contents).toString("base64")}`);

let dialogs;
beforeEach((t) => {
  dialogs = [];
  const roles = [{ name: "Salesperson" }, { name: "Basic User" }];
  globalThis.Xrm = {
    Navigation: { openErrorDialog: async (options) => void dialogs.push(options.message) },
    Utility: {
      getGlobalContext: () => ({ userSettings: { roles: { get: (matches) => roles.filter(matches) } } }),
      getResourceString: (name, key) => (key === "hello" ? `${name}: Hallo` : null),
    },
  };
  t.mock.method(console, "error", () => {});
});

const form = { name: "form" };
const context = { getFormContext: () => form };

test("the handler creates a script for the form and runs load", async () => {
  const loaded = [];
  class Script extends FormScript {
    load() {
      loaded.push([this.form, this.context]);
    }
  }

  const handler = onLoad(Script);
  await handler(context);
  await handler(context);

  assert.deepEqual(loaded, [[form, context], [form, context]]);
  assert.deepEqual(dialogs, []);
});

test("errors of load and of handlers are shown to the user", async () => {
  let changed;
  class Script extends FormScript {
    prefix = "No ";
    async load() {
      changed = this.handler(this.change);
      throw new Error("Load failed");
    }
    async change(what) {
      await null;
      throw new Error(this.prefix + what);
    }
  }

  await onLoad(Script)(context);
  await changed("name");

  assert.deepEqual(dialogs, ["Load failed", "No name"]);
});

test("a handler runs at once, so that it can stop the save", () => {
  let prevented = false;
  class Script extends FormScript {
    load() {
      void this.handler(this.save)({ preventDefault: () => (prevented = true) });
    }
    save(event) {
      event.preventDefault();
    }
  }

  void onLoad(Script)(context);

  assert.ok(prevented);
});

test("hasRole needs one of the roles", () => {
  assert.ok(hasRole("System Administrator", "Salesperson"));
  assert.ok(!hasRole("System Administrator"));
});

test("resourceStrings gives the key for a missing string", () => {
  const text = resourceStrings("cts_/strings/account");
  assert.equal(text("hello"), "cts_/strings/account: Hallo");
  assert.equal(text("missing"), "missing");
});
