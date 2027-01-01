import { Container } from "./container";
import { CasualGreeter, Clock, FormalGreeter, Greeter, SystemClock } from "./greeting";

export function configure(formal: boolean): Container {
  return new Container()
    .register<Clock>("clock", () => new SystemClock())
    .register<Greeter>("greeter", (c) => (formal ? new FormalGreeter() : new CasualGreeter(c.resolve<Clock>("clock"))));
}
