import { execFileSync } from "node:child_process";
import { readFileSync, renameSync, rmSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { build } from "esbuild";

process.chdir(import.meta.dirname);
rmSync("dist", { recursive: true, force: true });

const tsc = createRequire(import.meta.url).resolve("typescript/bin/tsc");
const notice = "XrmQuery of XrmDefinitelyTyped 6.6.1, for Web API 9.2. Copyright (c) 2017 Delegate A/S, MIT License: https://github.com/crm-guys/dataverse-cli/blob/main/npm/NOTICE.md";
const compile = (project) => execFileSync(process.execPath, [tsc, "-p", project], { stdio: "inherit" });

// dv ships this file too, so it is part of the repository; CI checks that it is up to date
const declarations = "types/dg.xrmquery.web.d.ts";
compile("tsconfig.xrmquery.json");
renameSync("dist/xrmquery.d.ts", declarations);
writeFileSync(declarations, `// ${notice}\n\n${readFileSync(declarations, "utf8").replaceAll("\r\n", "\n")}`);

compile("tsconfig.json");

const options = { bundle: true, target: "es2017", logLevel: "warning" };
await Promise.all([
  ...["index", "xrmquery"].flatMap((name) => [
    build({ ...options, entryPoints: [`src/${name}.ts`], format: "esm", outfile: `dist/${name}.mjs` }),
    build({ ...options, entryPoints: [`src/${name}.ts`], format: "cjs", outfile: `dist/${name}.cjs` }),
  ]),
  // to deploy as a web resource for scripts that are not bundled
  ...[false, true].map((minify) =>
    build({
      ...options,
      entryPoints: ["src/xrmquery.ts"],
      format: "iife",
      minify,
      banner: { js: `/*! ${notice} */` },
      outfile: `dist/xrmquery${minify ? ".min" : ""}.js`,
    })),
]);
