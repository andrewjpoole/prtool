export interface Greeter {
  greet(name: string): string;
}

export interface Clock {
  now(): Date;
}

export class FormalGreeter implements Greeter {
  greet(name: string): string {
    return `Good day, ${name}.`;
  }
}

export class CasualGreeter implements Greeter {
  constructor(private readonly clock: Clock) {}

  greet(name: string): string {
    return `Hey ${name}, it is ${this.clock.now().toISOString()}.`;
  }
}

export class SystemClock implements Clock {
  now(): Date {
    return new Date();
  }
}

export class FixedClock implements Clock {
  constructor(private readonly value: Date) {}

  now(): Date {
    return this.value;
  }
}
