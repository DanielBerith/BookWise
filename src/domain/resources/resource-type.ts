import { AggregateRoot } from "../common/entity.js";
import { Guard } from "../common/guard.js";

export interface ResourceTypeState {
  id: number;
  version: number;
  code: string;
  name: string;
  createdAt: Date;
}

export class ResourceType extends AggregateRoot {
  static readonly CodeMaxLength = 20;
  static readonly NameMaxLength = 100;

  readonly code: string;
  readonly createdAt: Date;
  #name: string;

  private constructor(state: ResourceTypeState) {
    super(state.id, state.version);
    this.code = state.code;
    this.createdAt = state.createdAt;
    this.#name = state.name;
  }

  static create(code: string, name: string, now: Date): ResourceType {
    return new ResourceType({
      id: 0,
      version: 0,
      code: Guard.code(code, "Code", ResourceType.CodeMaxLength),
      name: Guard.text(name, "Name", ResourceType.NameMaxLength),
      createdAt: now,
    });
  }

  static restore(state: ResourceTypeState): ResourceType {
    return new ResourceType(state);
  }

  get name(): string {
    return this.#name;
  }

  rename(name: string): void {
    this.#name = Guard.text(name, "Name", ResourceType.NameMaxLength);
  }
}
