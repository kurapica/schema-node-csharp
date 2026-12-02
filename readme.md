# SchemaNode

> **Executable Structured Semantic Language**
>
> A low-level kernel that starts from the structured description of semantic entities and explores public semantic consensus and the multi-dimensional semantic space.

[点击查看中文版](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/zh/Readme.md)

SchemaNode is not a low-code platform, form engine, ORM, or API documentation tool.

It attempts to decouple semantic definitions from concrete execution, so that semantics no longer depend on any single execution layer, but become a foundation that different execution layers jointly follow, interpret, and execute independently.

At the same time, SchemaNode is exploring a direction with longer-term significance: **enabling AI to understand, construct, compose, and execute complex software systems.**

Through structured semantics, composable functions, and workflows, AI no longer merely generates code or calls external APIs; under explicit semantic constraints, it can progressively build software applications with deterministic execution capabilities.

🚀 **[5-Minute Quick Demo](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/tryit/01-type.md)**

📖 **Quick Start Guide**
    - [Semantic Type Configuration](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/useit/01-types.md)
    - [Application Configuration](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/useit/02-apps.md)
    - [Workflow Configuration](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/useit/03-workflow.md)
    - [Integration](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/useit/04-integration.md)
    - [Frontend View Customization and Usage](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/useit/05-views.md)
    - [WPF Host Integration](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/useit/06-wpf.md)
    - [Avalonia Host Integration](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/useit/06-avalonia.md)

📖 **[Architecture Documentation](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/architecture/01-why.md)**

📖 **[Kernel Introduction](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/core/01-prototype.md)**

📖 **[App Dialect Introduction](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/app/01-overview.md)**

💬 **[Design Discussions](https://github.com/kurapica/schema-node-csharp/discussions)**

**Recommended reading paths:**

* Architecture- and concept-oriented readers: start with [Architecture Documentation](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/architecture/01-why.md) + [Kernel Introduction](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/core/01-prototype.md)
* AI / software-factory-oriented readers: start with [Architecture Documentation](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/architecture/01-why.md) + [Software Factory Introduction](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/architecture/08-factory.md)
* Frontend- and configuration-oriented readers: start with [5-Minute Quick Demo](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/tryit/01-type.md) + Quick Start Guide
* Business developers: start with Quick Start Guide + [App Dialect Introduction](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/app/01-overview.md)

---

## Example

Here is a simple MinMax struct type, the relation will use min value as max value's low-limit property as constraint, it works both WPF and web, also the backend, those types are platform in-dependent.

![minmax](./Doc/pic/minmax.gif)

---

## Structured Semantics and Software Construction for AI

AI already has considerable code-generation, tool-calling, and task-planning capabilities, yet when building complex software it still faces a fundamental question:

**How can AI obtain a unified understanding of a software system's structure, business constraints, and execution behavior?**

SchemaNode attempts to solve this problem from the semantic layer.

It does not take natural language or prompts as the final software definition; instead, through structured semantics, it organizes entities, properties, associations, functions, and execution flows into a system that can be validated, composed, and executed.

On this foundation:

- **Semantic functions as AI Tools**: Functions carry structured parameters, types, and execution semantics, so they can directly become tools that AI can understand and call, without designing a separate description system for every tool.
- **Workflows as AI's execution carrier**: Workflows can organize functions, conditions, and other workflows; AI can call a workflow, and can also participate in the execution of complex tasks as a workflow node.
- **AI-driven semantic type construction**: AI can progressively create and configure semantic types according to a goal, continuously correcting them through real-time structural validation and semantic consistency feedback, instead of relying on generating a complete configuration in one shot.
- **Semantics-based automatic software construction**: By combining semantic types, functions, relations, applications, and workflows, AI can progressively build complex software applications and leave actual execution to the deterministic execution layer.

The key here is not to let AI replace a traditional software runtime, but to establish a more stable foundation for structured collaboration between AI and software systems.

SchemaNode decomposes complex software construction into composable semantic operations and workflow nodes, so that each AI node only needs to take on a local task with clear boundaries and a specific goal, and to cooperate through structured inputs, outputs, and real-time validation feedback.

This design not only lowers the overall capability a single large model must have for one task, but also means that complex tasks no longer depend entirely on one-shot planning and generation by the model; they can be completed step by step through multiple constrained stages.

**AI is responsible for understanding, planning, and local construction; semantics are responsible for expression and constraints; workflows are responsible for organization and collaboration; the execution layer is responsible for deterministic running.**

This is also the direction SchemaNode explores for AI Agents and future software construction systems with greater autonomy.

## Core Idea

**SchemaNode is not about writing business rules faster — it attempts to make business semantics themselves become structures that can be described, composed, and executed.**

- **Separation of Semantics and Execution**: Business semantics exist as structured definitions, while concrete execution is the responsibility of the execution layer. The same semantics can be independently interpreted and executed in different execution environments.

- **A Composable Semantic Foundation**: Meta, Property, Relation, and Function serve as the current fundamental semantic primitives, from which higher-level semantic types and semantic dialects are constructed through composition.

- **Public Semantic Consensus**: Provides a common structural and processing foundation for semantic definitions in different domains, without prescribing in advance what business semantics all domains should use.

- **Semantic Consistency**: Through structured definitions and cross-semantic relation analysis, potential inconsistencies among data, constraints, functions, and execution behavior are discovered, providing a feedback foundation for AI to build and maintain complex systems.

SchemaNode does not attempt to cover all domains. What it explores is a common foundation capable of defining, carrying, and executing different semantics.

## Practice from a Real-World System

An agricultural carbon-sink certification system with 700+ data tables for the first phase, involving extremely complex data associations, computation constraints, result traceability, and dynamic standards.

This was a real project completed in an era without AI assistance. Post-hoc evaluation shows that traditional development paradigms would require 120+ person-months, and due to the extremely high business complexity, smooth delivery was almost impossible in reality.

But under the design of "separation of semantics and execution," a 4-person team completed the first phase of construction in 3 months — no overtime throughout and an extremely low bug rate.

This drove us to think further: when data, constraints, associations, and rules are all described by a unified structured semantics, do they still need to be re-implemented repeatedly in the database, backend, APIs, and frontend?

And when AI gains the ability to understand and compose these semantics, can the way software is built change further?

SchemaNode continues to develop along these questions.

## Current Implementation

The open-source version currently includes:

- **Semantic Kernel**: Implemented in C# and TypeScript, used to interpret and execute public semantics.

- **App Dialect**: Oriented toward general data processing and permission management; already used to validate application scenarios such as CRUD, permissions, data associations, and ETL.

- **Workflow**: Provides composable workflow execution capabilities, supports the composition of functions and workflows, and explores how AI nodes participate in structured task execution.

- **Semantic Editor**: Configures and processes semantic types based on the public semantic foundation, exploring the reuse of semantic definitions across different execution platforms.

These implementations are used to validate the actual capabilities of the semantic kernel, and do not mean that SchemaNode's semantic system or multi-dimensional semantic space is complete.

## Deeper Exploration

The architecture documentation systematically introduces SchemaNode's design motivations, semantic primitives, definition domain, semantic types, semantic dialects, and public semantic consensus.

- 📖 [01. Semantic Drift and Execution Projections: Why We Need Executable Structured Semantics](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/architecture/01-why.md)
- 📖 [02. How to Construct the Multi-Dimensional Semantic Space](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/architecture/02-how.md)
- 📖 [03. Semantic Prototypes: The Minimal Contract with the Execution Layer](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/architecture/03-prototype.md)
- 📖 [04. The Definition Domain and Public Semantic Consensus](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/architecture/04-definition.md)
- 📖 [05. Semantic Dialects](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/architecture/05-dialect.md)
- 🧪 [Online Demo and Execution Validation](https://github.com/kurapica/schema-node-csharp/blob/main/Doc/en/tryit/01-type.md)
- 💻 [Source Code and Contributions](https://github.com/kurapica/schema-node-csharp)

**We have only opened up a small part of the multi-dimensional semantic space. The true multi-dimensional semantic space, and its potential in AI-driven software construction, still awaits further exploration.**

## Contact

You can join the community on [Discord](https://discord.gg/5xZuk7kMpz).

You can also join the QQ group: [1043828069](https://qm.qq.com/cgi-bin/qm/qr?k=q7Fr8seFSdRzgAD-j5d3OZDKIWNNES3U)
