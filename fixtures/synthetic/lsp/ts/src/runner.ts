import { Greeter } from "./greeting";

export class Runner {
  constructor(private readonly greeter: Greeter) {}

  run(name: string): string {
    return this.greeter.greet(name);
  }

  runAll(names: string[]): string[] {
    return names.map((n) => this.run(n));
  }
}
