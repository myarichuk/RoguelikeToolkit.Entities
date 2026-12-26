# Architecture and Design

## Introduction

`RoguelikeToolkit.Entities` provides an advanced Entity Component System (ECS) factory implementation built on top of [DefaultEcs](https://github.com/Doraku/DefaultEcs). It allows you to construct entities using JSON or YAML templates with support for inheritance and hierarchies.

## Entity Creation Flow

The following sequence diagram illustrates the flow when a user requests an entity to be created via `EntityFactory`:

```mermaid
sequenceDiagram
    participant App as Application
    participant EF as EntityFactory
    participant ER as EntityTemplateRepository
    participant PC as SpawnPlanCache
    participant IR as EntityInheritanceResolver
    participant CF as ComponentFactory
    participant W as DefaultEcs World

    App->>EF: TryCreate("Enemy")
    EF->>ER: TryGetByName("Enemy")
    ER-->>EF: Returns raw EnemyTemplate
    EF->>PC: Get(EnemyTemplate)
    opt first use of the template
        PC->>IR: GetEffectiveTemplate(EnemyTemplate)
        note right of IR: Merges components<br/>from all inherited templates
        IR-->>PC: Returns EffectiveTemplate
        loop for each Component
            PC->>CF: Compile(ComponentType, ComponentData)
            CF-->>PC: Returns ComponentBlueprint (members matched, values converted)
        end
        note right of PC: Compiles embedded templates too,<br/>and rejects embedding cycles
    end
    PC-->>EF: Returns SpawnPlan

    EF->>W: CreateEntity()
    W-->>EF: Returns empty Entity
    note right of EF: SpawnPlan sets tags and components,<br/>spawns the children and links them.<br/>If anything throws, the entity and<br/>its children are disposed.

    EF-->>App: Returns constructed Entity
```

What a plan may share between entities:

- **Struct components** are copied from one prepared value, if every field of the type is immutable. Otherwise a new
  instance is populated per spawn, because even a property setter may have allocated something mutable.
- **Class components, nested objects and lists** are always created per spawn.
- **Registered parsers** run per spawn, since they may return mutable objects. The built-in dice parser does not.
- **Tags** are shared with the template until an entity changes its own (copy-on-write).

## Template Inheritance Flow

When templates inherit from one another, `EntityInheritanceResolver` uses a caching mechanism to build a flattened effective template.

```mermaid
sequenceDiagram
    participant IR as EntityInheritanceResolver
    participant ER as EntityTemplateRepository

    IR->>IR: GetEffectiveTemplate("GoblinWarrior")
    alt Exists in Cache
        IR-->>IR: Return cached EffectiveTemplate
    else Not in Cache
        IR->>ER: TryGetByName("Goblin")
        ER-->>IR: Return BaseTemplate
        IR->>IR: GetEffectiveTemplate("Goblin") (recursive)
        note right of IR: Traverses all base templates
        IR->>IR: Merge Base components into GoblinWarrior
        IR->>IR: Cache EffectiveTemplate
        IR-->>IR: Return new EffectiveTemplate
    end
```
