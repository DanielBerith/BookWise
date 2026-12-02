import { z } from "zod";
import { ResourceType } from "../../domain/resources/resource-type.js";
import { ConflictError } from "../common/errors.js";
import { type Paged } from "../common/paging.js";
import { code, object, pagingShape, parse, query, text } from "../common/validation.js";
import { found, type AppUnitOfWork } from "../repositories.js";

export const ResourceTypeEntity = "Resource type";

export const createResourceTypeRequest = object({ code: code(ResourceType.CodeMaxLength), name: text(ResourceType.NameMaxLength) });
export const renameResourceTypeRequest = object({ name: text(ResourceType.NameMaxLength) });
export const resourceTypeQuery = z.object({ search: query.text(), ...pagingShape });

export interface ResourceTypeDto {
  id: number;
  code: string;
  name: string;
  resourceCount: number;
  createdAt: Date;
}

function toDto(type: ResourceType, resourceCount: number): ResourceTypeDto {
  return { id: type.id, code: type.code, name: type.name, resourceCount, createdAt: type.createdAt };
}

export class ResourceTypeService {
  readonly #uow: AppUnitOfWork;

  constructor(uow: AppUnitOfWork) {
    this.#uow = uow;
  }

  list(input: unknown): Paged<ResourceTypeDto> {
    const filter = parse(resourceTypeQuery, input);
    return this.#uow.read((tx) => {
      const page = tx.resourceTypes.list(filter);
      const counts = tx.resources.countByType(page.items.map((t) => t.id));
      return { ...page, items: page.items.map((t) => toDto(t, counts.get(t.id) ?? 0)) };
    });
  }

  get(id: number): ResourceTypeDto {
    return this.#uow.read((tx) => {
      const type = found(tx.resourceTypes.get(id), ResourceTypeEntity, id);
      return toDto(type, tx.resources.countByType([id]).get(id) ?? 0);
    });
  }

  create(actor: string, input: unknown): Promise<ResourceTypeDto> {
    const request = parse(createResourceTypeRequest, input);
    return this.#uow.write(actor, (tx) => {
      const type = ResourceType.create(request.code, request.name, tx.now);
      if (tx.resourceTypes.codeTaken(type.code)) {
        throw new ConflictError(`Resource type code ${type.code} is already in use.`);
      }
      tx.resourceTypes.add(type);
      tx.save();
      return toDto(type, 0);
    });
  }

  rename(actor: string, id: number, input: unknown): Promise<ResourceTypeDto> {
    const request = parse(renameResourceTypeRequest, input);
    return this.#uow.write(actor, (tx) => {
      const type = found(tx.resourceTypes.get(id), ResourceTypeEntity, id);
      type.rename(request.name);
      return toDto(type, tx.resources.countByType([id]).get(id) ?? 0);
    });
  }
}
