import { total } from "./refused.ts";
import lodash from "lodash";
import { readFileSync } from "node:fs";
import { nothing } from "./absent.ts";
console.log(total, lodash, readFileSync, nothing);
