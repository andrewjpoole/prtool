import { configure } from "./composition";
import { Greeter } from "./greeting";
import { Runner } from "./runner";

const container = configure(true);
const runner = new Runner(container.resolve<Greeter>("greeter"));
for (const line of runner.runAll(["Ada", "Grace"])) {
  console.log(line);
}
