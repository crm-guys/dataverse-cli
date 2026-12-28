// Builds the files in lib and types from src/xrmquery.ts. They are part of the repository, because dv
// ships them and its own build needs no Node; CI checks that they are up to date.
import { execFileSync } from "node:child_process";
import { readFileSync, rmSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { build } from "esbuild";

process.chdir(import.meta.dirname);

const notice =
  "XrmQuery of XrmDefinitelyTyped 6.6.1, for Web API 9.2. Copyright (c) 2017 Delegate A/S, MIT License: https://github.com/crm-guys/dataverse-cli/blob/main/THIRD-PARTY-NOTICES.md";

const tsc = createRequire(import.meta.url).resolve("typescript/bin/tsc");
execFileSync(process.execPath, [tsc, "-p", "tsconfig.json"], { stdio: "inherit" });
const declarations = readFileSync("build/xrmquery.d.ts", "utf8").replaceAll("\r\n", "\n");
writeFileSync("types/dg.xrmquery.web.d.ts", `// ${notice}\n\n${declarations}`);
rmSync("build", { recursive: true });

await Promise.all(
  [false, true].map((minify) =>
    build({
      entryPoints: ["src/xrmquery.ts"],
      outfile: `lib/dg.xrmquery.web${minify ? ".min" : ""}.js`,
      bundle: true,
      format: "iife",
      target: "es2017",
      minify,
      banner: { js: `/*! ${notice} */` },
      logLevel: "warning",
    }),
  ),
);
