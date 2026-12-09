# The Link–Extend–Federate–Inherit Process

A reusable workflow — a *skill* — for multi-party iModel work. One party authors
the architecture model. Everyone else builds on it **by linking to it, never by
copying or editing it**. The author federates everything that comes back, and
changes flow through the cycle as inheritance, not as rework.

This process was designed during the Bentley iTwin Studio Hackathon 2026
(2611 Labs, "Arc") and is written to be picked up by any other team or model
that wants to work the same way.

---

## The roles

| Role | Who | What they hold |
|---|---|---|
| **Author** | The architecture team | The base iModel — the building: `BuildingSpatial` skeleton, `ArchitecturalPhysical` walls/floors/ceilings, `StructuralPhysical` structure, grids |
| **Contributors** | Any other discipline or team (structure, MEP, analysis, site…) | Their *own* iModels, which link to the base model and add their own data about it |
| **Services** | Automated agents/tools watching the models | Derived outputs — schedules, QA, classifications — published as extended data and new model versions |

## The cycle

```
  1. AUTHOR          2. LINK              3. EXTEND
  ┌──────────┐      ┌──────────────┐      ┌────────────────────┐
  │ Arc model│─────►│ Contributors │─────►│ Contributor models │
  │ published│      │ receive the  │      │ link the base, add │
  │ as a link│      │ model by ref │      │ their own elements │
  └──────────┘      └──────────────┘      └─────────┬──────────┘
        ▲                                           │
        │                                           ▼
  6. INHERIT          5. FEDERATE         4. RETURN
  ┌──────────┐      ┌──────────────┐      ┌────────────────────┐
  │ Author   │◄─────│ One view:    │◄─────│ Models handed back │
  │ accepts  │      │ base + every │      │ to the author,     │
  │ updates  │      │ linked model │      │ links intact       │
  └──────────┘      └──────────────┘      └────────────────────┘
        │
        ▼  cycle repeats — every change round-trips the same way
```

### 1. Author and publish

The author creates the base model and publishes it **as a link** (an iTwin /
iModel reference, or a local `.bim` for desktop work). Publishing means: the
model is identified, versioned, and readable by everyone in the cycle. The
author's model is the single source of truth for architecture.

### 2. Link, don't copy

Contributors receive the model **by reference**. In Bis terms the link is
first-class: `bis:ExternalSource` and link relationships let a contributor's
model cite the base model's elements — "this duct run serves *that* space" —
without importing, duplicating, or taking ownership of them. If a contributor's
copy of the architecture can drift from the author's, the process has already
failed; linking is what prevents it.

### 3. Extend by adding, in your own model

A contributor's work lives in **their own iModel** (or their own model/partition
within a shared iModel). They add elements of their own — ducts, calculations,
annotations, classifications — that *reference* base elements. They never edit
the base model. Extension is additive; authorship stays clean; any
contributor's model can be dropped from the federation without touching
anyone else's work.

### 4. Return

Contributor models are handed back to the author — as links, with the
references intact. Nothing is merged, flattened, or baked in transit.

### 5. Federate

The author opens **one view containing everything**: the base model plus every
linked contributor model.

- Within one iModel this is native: a `ViewState` selects the viewed models,
  `PerModelCategoryVisibility` controls each model's categories, and selection
  is unified across models.
- Across iModels, the recommended pattern is a **host iModel** whose only
  content is `ExternalSource` references to the others — it owns nothing and
  cites everything, so the federation's membership is itself data.
- In the federated view, **referenced models render as context**: visible,
  toggleable per model, selectable with provenance ("Column · Structural
  model · C/1") — and not editable from the author's tool. Only the author's
  own model is editable. Federation is read-only by construction.

### 6. Inherit

Federation shows the author what everyone else has done. **Inheritance is how
selected updates enter the author's model — deliberately, at the author's
click, never automatically.**

- Updates arrive as **extended data** (for example `jsonProperties` payloads
  keyed to base elements) or as referenced elements in a contributor model.
- The author's tool lists pending updates with their source and reasoning
  ("Space Studio 01 — classified no-route (sensitive) by agent-watcher").
- The author accepts all, some, or none. Accepted updates are written into the
  base model **by the author's own tool, under the author's identity**. The
  contributor's model is unchanged; the base model now carries the inherited
  data with its provenance (`classifiedBy`, source model, source version).

### Then it cycles

The base model has changed. Contributors' links still resolve — they pointed
at elements, not copies — so the next round starts from the new version with no
re-issue, no re-import, no merge conflict. Every change round-trips:
author → link → extend → return → federate → inherit → author…

## Services: auto-updates ride the same cycle

Automated services (agents, checkers, classifiers) are contributors with a
keyboard. The rules don't change:

- A service **watches** the base model (new versions, new commits) and
  computes what it computes: schedules, QA findings, classifications such as
  **route / no-route** — whether mechanical services may route over a space,
  or whether the space is sensitive and services must stay out.
- It publishes results the contributor way: **extended data keyed to base
  elements, in its own files/models, with provenance** — never by writing the
  base model.
- When the author inherits, the service's update becomes part of the base
  model and shows up in the **next version** of every model that consumes it —
  including the service's own future outputs, which are regenerated from the
  new base, never patched.
- A service that notices a change says what changed ("Studio 01 grew
  48 → 54 m², classification unchanged"). Derived data is always regenerable
  from the current base plus its recorded source version.

## The invariants (the skill in five lines)

1. **One author per model.** Everyone else links.
2. **Reference, don't copy; extend, don't edit.**
3. **Federation is a view, not a merge.** Models stay separate and owned.
4. **Inheritance is explicit.** Updates enter a model only at its author's
   action, carrying their provenance.
5. **Derived data is regenerated, never patched** — and always names the
   version it was derived from.

Follow those five and any number of people and services can build on one
architecture model without ever overwriting each other.

---

*Reference implementation: the Arc plan tool and its agent-watcher companion
(`labs-2611/Bentley-Hackathon-Arc`) — the app draws the base model, the watcher
classifies spaces as extended data, and the app's AGENT UPDATES panel is the
inherit step.*
