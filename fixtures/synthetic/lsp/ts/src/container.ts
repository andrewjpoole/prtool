export class Container {
  private readonly factories = new Map<string, (c: Container) => unknown>();

  register<T>(key: string, factory: (c: Container) => T): Container {
    this.factories.set(key, factory);
    return this;
  }

  resolve<T>(key: string): T {
    return (this.factories.get(key) as (c: Container) => T)(this);
  }
}
