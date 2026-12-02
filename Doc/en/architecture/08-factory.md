# 08. Software Factory: AI-Driven Structured Software Construction

> **From semantic introspection to capability composition, making AI an assembler in the software construction pipeline.**

> Document status:
>
> This document introduces SchemaNode's architectural direction and staged design for AI-driven software construction. The related mechanisms are being progressively implemented and validated in a closed loop, and some interfaces and implementation details may change as the project evolves. The long-term goals described here do not mean that all capabilities have already been completed.

## 1. From AI Tool to Software Construction

Large models already have considerable natural language understanding, task planning, code generation, and tool-calling capabilities. However, when building complex software, simply letting AI call existing APIs or generate code still leaves several problems:

- AI needs to understand a large amount of system documentation and interface definitions.
- Complex tasks often depend on long contexts and multi-round reasoning.
- Generated results can hardly guarantee the consistency of structures, constraints, and associations.
- Business intent and concrete implementation are mixed together, making independent validation and continuous maintenance difficult.
- When system capabilities change, static prompts and tool descriptions tend to go out of date.

SchemaNode attempts to solve these problems from the structured semantic layer.

It does not take natural language or prompts as the final software definition; instead, it describes entities, properties, associations, functions, and execution flows through unified semantic structures, making them objects that can be queried, composed, validated, and executed.

On this foundation, AI does not merely call predefined tools: it can progressively understand system capabilities, build new semantic definitions, and compose these capabilities through workflows, ultimately participating in the construction and maintenance of complex software applications.

The core idea here is:

**AI is responsible for understanding, planning, and construction; semantics are responsible for expression and constraints; workflows are responsible for organization and collaboration; the execution layer is responsible for deterministic running.**

## 2. Progressive Semantic Introspection

To enable AI to build software, it must first understand the Runtime it operates in, as well as the capabilities the Runtime actually has.

Traditional approaches usually organize system descriptions, API documentation, tool definitions, and other information into prompts in advance, requiring the model to understand the entire system before a task starts. This not only increases the context burden, but also tends to cause information drift as the system evolves.

SchemaNode adopts an introspection mechanism that exposes the structure and capabilities of the Runtime to AI as structured data.

AI does not need to master the entire system in advance; through a set of basic introspection functions, it progressively obtains the information required by the current task.

For example:

1. Query the entry prototypes currently available in the system.
2. Obtain the structure and sub-prototypes of a target prototype.
3. Query the property list, type definitions, and configuration constraints.
4. Obtain the Display description of a property and its related processing functions.
5. Further query association semantics and execution capabilities as the task requires.

This approach does not require AI to memorize the entire Runtime in a prompt; it allows AI to dynamically explore according to the current task.

We call this approach:

**Progressive Semantic Introspection.**

It brings two direct advantages:

- **Reduced context burden**: AI only needs to obtain the semantic information required by the current task, instead of loading the entire system at once.
- **Adaptation to Runtime evolution**: when prototypes, properties, or execution capabilities change, AI can obtain the latest definitions through introspection instead of relying on static documentation.

Introspection itself is also part of semantic functions. The system exposes these capabilities to AI through a unified function-calling mechanism, rather than maintaining a separate knowledge base that drifts away from the Runtime.

This also means that different semantic dialects can expose their own structures to AI in the same way, so that AI can learn new semantic systems through introspection without relying on fixed descriptions written separately for each dialect.

## 3. AI: A Non-Deterministic Semantic Function

SchemaNode does not treat AI as an external system that requires separate orchestration and special constraints; it treats AI as a kind of function within the semantic execution system.

An ordinary semantic function usually has clear inputs, execution logic, and outputs:

- Inputs are defined by structured parameters.
- Execution is handled by the Runtime.
- Outputs follow a defined type.

In its external form, an AI function stays consistent with an ordinary function; the difference lies mainly in the internal execution mechanism:

- Inputs may include prompts, context data, and available tools.
- Execution is performed by a large model and may include multiple rounds of Tool Calling.
- Outputs are constrained by structured types.

Therefore, AI can take on different kinds of tasks:

- Natural language understanding and information extraction.
- Type determination and classification.
- Structured data generation.
- Business decisions and conditional judgments.
- Generating the data needed for subsequent processing according to the context.

It can be a general content-generation function, or a function for a specific decision.

**SchemaNode does not attempt to restrict AI's internal reasoning process; instead, through structured inputs, callable capabilities, and strongly typed outputs, it brings AI into a unified semantic execution system.**

### 3.1 Prompt as a Dedicated Semantic Type

Prompts are an important input for AI execution, but they serve a different purpose than ordinary text.

Therefore, SchemaNode plans to provide a dedicated `system.prompt` string type to explicitly express prompt semantics.

This means that prompts are no longer just ordinary strings scattered across code or workflow configurations; they can participate in the unified semantic definition and processing system.

In the future, capabilities such as prompt templates, parameter references, editing presentation, and version management can be extended on this basis.

### 3.2 Context and Capability Boundary of AI Nodes

When running as a workflow node, an AI node can be configured with:

- An independent Prompt.
- Input data from other workflow nodes.
- The dedicated Tools to use.
- An explicit output semantic type.

A Tool can point to an ordinary semantic function or to another workflow.

Every AI node has an independent task boundary; it does not need to inherit the conversational context of the entire workflow, nor does it need to know all the information of other nodes.

Nodes pass results to each other through structured data, rather than relying on a shared conversation history to carry implicit state.

To a workflow, an AI node is not fundamentally different from an ordinary execution node: it receives data, completes a task, and returns a result that subsequent nodes can consume directly.

This design shifts the complexity of complex tasks to the organization and composition of workflows, rather than requiring a single model to undertake overly complex tasks.

**Each AI node only needs to complete a local task with clear boundaries, thus lowering the demands on a large model's overall capability, context size, and single-inference complexity.**

## 4. Workflow: Composable Execution and Tool System

A workflow is not only a way to orchestrate business processes; it is also the organizational form of composite execution capabilities in SchemaNode.

A workflow can contain ordinary semantic functions, AI nodes, conditional branches, and other sub-workflows.

A workflow itself has explicit inputs and outputs, so it can serve not only as an internal execution unit but also directly as a Tool that AI can call.

This produces two unified ways of calling:

1. **Sub-workflow invocation**: one workflow uses another workflow as an execution step.
2. **AI Tool invocation**: AI selects and executes a workflow through Function Calling.

Both ways use the same set of workflow definition and execution mechanisms; there is no need to maintain two separate tool implementations.

### 4.1 Workflow as Tool

Take semantic type generation as an example.

A user raises a requirement in an AI Chat, hoping to create a new semantic type.

The AI Chat does not need to know the definition details of all semantic types; it only needs a general `generate_type` workflow as a Tool.

That workflow receives the user's requirement and, through an internal AI node, decides which type-definition approach should be used.

For example:

- `gen_struct`: generate a struct type.
- `gen_enum`: generate an enum type.
- `gen_function`: generate a function definition.
- `gen_relation`: generate a relation definition.

AI selects the corresponding sub-workflow according to the current requirement and completes the specific generation task.

The generated result can then be handed to other workflow nodes for structural validation, default-value handling, association completion, and subsequent processing.

Finally, `generate_type` returns a structured result that meets the convention.

Its execution process can be summarized as:

```text
AI Chat
    |
    | Function Calling
    v
generate_type
    |
    v
AI Node: type determination
    |
    +---- gen_struct
    |
    +---- gen_enum
    |
    +---- gen_function
    |
    +---- gen_relation
    |
    v
Structural validation and post-processing
    |
    v
Return the semantic type definition
```

What matters most here is that the external AI only needs to understand the input/output contract of `generate_type`, without knowing how type generation is accomplished internally.

The workflow encapsulates the concrete implementation and also allows internal capabilities to evolve independently.

### 4.2 Unifying AI Chat and AI Nodes

AI Chat and the AI nodes inside a workflow can use the same workflow Tool mechanism.

For example:

- AI Chat can call `generate_type`.
- An AI node can also call `generate_type`.
- `generate_type` can internally call `gen_struct`.
- `gen_struct` can continue to use other semantic functions and workflows internally.

Therefore, a workflow can serve both external conversations and act as a component of other workflows.

The same capability does not need to be reimplemented just because the caller is different.

## 5. Capability Composition and Self-Extension

A workflow can call other workflows, and a workflow itself can act as an AI Tool.

This means AI can not only use existing capabilities, but also build new composite capabilities from existing ones.

For example, the system provides:

- Prototype and property introspection functions.
- Basic semantic type generation workflows.
- Function definition generation workflows.
- A workflow definition generation workflow, `gen_workflow`.

AI can use these basic capabilities to create new workflows that combine multiple semantic functions and existing workflows into new business processing capabilities.

Once validated and registered, the new workflow can in turn be called as a new Tool by other AI nodes or AI Chats.

This forms a process of layer-by-layer construction:

```text
Runtime basic capabilities
    |
    +---- semantic introspection
    |
    +---- semantic functions
    |
    +---- type generation
    |
    v
Build a new Workflow
    |
    v
Obtain new composite capabilities
    |
    v
Called by other Workflows / AI Nodes
    |
    v
Continue building higher-level capabilities
```

In this way, workflows themselves also become objects that AI can build.

This does not mean that AI can modify the Runtime without restriction; it means that:

**Within the semantic boundaries and execution rules provided by the Runtime, AI can progressively extend the set of capabilities it can call by building new workflows.**

This is a mechanism of recursive composition based on existing capabilities.

As the number of basic semantic capabilities and workflows keeps growing, the system can gradually form higher-level composite capabilities, without requiring a single AI model to understand and implement the entire system at once.

## 6. Semantic Consistency and Construction Feedback

The fact that AI can generate structured semantics does not mean the generated result is inherently correct.

Structural validation can only address whether a local definition meets structural requirements, while complex software also involves relations between different semantic objects.

For example:

- Whether the result of a function satisfies the constraints of the target property.
- Whether the target type of a Relation is correct.
- Whether the input and output of a workflow match.
- Whether the effects produced by a function conflict with related semantic definitions.
- Whether there are potential inconsistencies among different App configurations.

These problems need to be discovered progressively through semantic consistency analysis.

SchemaNode treats semantic consistency as an important constraint mechanism in the software construction process, rather than an additional check after generation is complete.

In the software factory, it can take on the following responsibilities:

1. Perform structural validation on the semantic definitions generated by AI.
2. Analyze the associations and constraints between different semantic objects.
3. Discover potential conflicts across types, functions, and workflows.
4. Feed validation results and inconsistency information back to AI.
5. Let AI correct the definitions according to the feedback, and validate again.

For example, a function that deducts a balance allows the computation result to be negative, while the target balance property explicitly sets a minimum value of zero.

Checking the function and the property separately may both pass, but cross-semantic analysis can reveal the potential conflict between them.

This kind of information is no longer just a business rule in the developer's head; it can be analyzed from the semantic definitions already configured in the system.

### 6.1 From Human Judgment to Automatic Consistency Feedback

Semantic consistency is a capability that evolves over the long term; at present we should not assume that all business semantics can be judged automatically.

Its development can be divided into several stages:

- **Current stage**: structural validation and human judgment dominate, confirming whether the semantic intent generated by AI matches actual needs.
- **Development stage**: progressively add consistency analysis across semantic objects to discover more potential conflicts.
- **Long-term goal**: drive AI correction through automated analysis results, forming a continuous iterative construction feedback mechanism.

Compared with directly reviewing ordinary code that mixes business intent, control flow, and low-level implementation, this approach concentrates the objects of validation on relatively independent semantic definitions.

Even if human judgment is still required, the scope that needs review can be significantly narrowed.

More importantly, as consistency analysis capabilities continue to improve, AI can obtain increasingly reliable automatic feedback instead of relying entirely on manual inspection.

## 7. Observability and Execution Boundaries

AI nodes introduce a non-deterministic execution process, so complete workflow observability is required.

SchemaNode provides execution events to the outside through unified workflow execution logs and a streaming output mechanism.

For example:

```json
{
  "id": "ctx-id",
  "step": "node.ai.start",
  "status": "running",
  "message": "Processing...",
  "payload": null
}
```

Execution events can contain:

- The current workflow and node path.
- The node execution status.
- Tool call information.
- Structured inputs and outputs.
- Errors and validation feedback.

This information can be continuously output through mechanisms such as `IAsyncEnumerable` / Channel.

Different consumers can adopt different presentation approaches:

- **Developers**: view the complete node execution path, Tool call results, and error information for white-box debugging.
- **Frontend views**: present the execution chain in real time according to status and node path, turning the model waiting process into an observable interaction experience.
- **Ordinary users**: focus only on the final result, without needing to understand internal execution details.

A distinction needs to be made here between the observability of the execution process and the model's internal reasoning. The system focuses on traceable execution events, tool calls, and results, and does not rely on exposing the model's private chain of thought.

At the same time, the non-determinism of AI must not affect the execution boundaries of the entire system:

- Inputs must comply with the definition.
- Tool calls are controlled by permissions and capability boundaries.
- Outputs must satisfy the agreed type constraints.
- Subsequent execution is handled by ordinary workflow nodes.
- Failures, timeouts, and retries are managed uniformly by the execution layer.

AI can have considerable internal decision-making freedom, but when it interacts with other parts of the system, it still follows the public semantic contract.

## 8. Software Factory: AI as a Pipeline Assembler

The mechanisms above ultimately point to a longer-term goal: the software factory.

Traditional software development requires developers to handle business requirements, data structures, associations, business rules, execution flows, and concrete technical implementation at the same time.

SchemaNode splits these contents into semantic objects that can be described and composed independently, and provides a unified execution foundation.

When AI can understand these objects through introspection and progressively build them through workflows, the software construction process can be transformed into a structured pipeline.

For example, facing a software application construction requirement:

1. AI understands the requirement and decomposes business entities and functions.
2. It obtains the semantic definition capabilities of the current Runtime through introspection.
3. It builds semantic types using type generation workflows.
4. It defines business processing capabilities through function generation workflows.
5. It builds Relations and other semantic associations.
6. It organizes the business execution flow using workflow generation capabilities.
7. It builds the App, configuring data processing, permissions, and execution capabilities.
8. It discovers problems through structural validation and semantic consistency analysis.
9. It corrects the definitions according to the feedback, finally forming a runnable software application.

This process does not require AI to generate the entire software system in one shot.

On the contrary, each step can be a local task with clear inputs, outputs, and validation conditions. AI is responsible for completing these tasks step by step, workflows are responsible for organizing the whole process, and the Runtime is responsible for deterministic execution.

In the end, AI is no longer just a code generator, nor just a tool caller, but an assembly participant in the software construction pipeline.

It can participate in creating software, and it can also use the same mechanisms to understand existing semantic definitions, discover inconsistencies, and maintain existing systems.

**Software no longer has to be written directly by people only; it can also be progressively built by AI on the foundation of structured semantics and deterministic execution.**

## 9. Current Practice and Long-Term Direction

SchemaNode's current development focus is to progressively connect the complete chain between the semantic kernel, workflows, and AI.

There are several important staged goals:

- Complete the AI automatic definition of existing semantic types.
- Progressively expose the real structure and capabilities of the Runtime to AI through introspection functions.
- Validate the unified composition mechanism among AI nodes, semantic functions, and workflows.
- Validate AI's ability to build workflows themselves through `gen_workflow`.
- Progressively introduce semantic consistency analysis into the generation, validation, and correction process.
- Use the Workflow dialect as a sample to explore how other semantic dialects can expose their capabilities to AI through the same mechanism.

There is an important principle here:

**Rather than writing a separate set of AI usage instructions for every semantic dialect, let AI learn the Runtime structure of different dialects through a unified introspection mechanism.**

Workflow itself is also a semantic dialect of SchemaNode. It is both the organizational form of software execution capabilities and a practical object for validating how AI learns and builds new semantic systems.

When this mechanism can cover different semantic types and further support the automatic construction of complex applications, the software factory will truly form a complete closed loop.

## 10. The Final Delivery of the Software Factory

It should be clear that what the software factory ultimately delivers is not a workflow software product containing AI Agents, but a deterministic semantic application built by AI.

AI mainly participates in understanding, planning, defining, and assembling software. After semantic types, Relations, Functions, Workflows, and Apps have passed the necessary structural validation and semantic consistency checks, the Runtime interprets and executes them independently, without requiring continuous AI participation.

Of course, if the business itself requires natural language understanding, intelligent decision-making, or content generation, AI can still be retained as an optional runtime capability. But this is not a dependency introduced by default in the software factory.

We hope to continuously reduce the cost and time of software construction through task decomposition, workflow composition, semantic validation, and result reuse, so that the process from requirements to the generation and validation of deterministic semantic applications approaches the instantaneous.

When the construction cost is low enough, validation is fast enough, and generated results can be continuously reused, the first stage of the software factory can be regarded as complete.

AI is responsible for producing software, while the final delivered software does not have to depend on AI to run.

## 11. Further Exploration: From Structured Semantics to More Autonomous Software Construction

From a longer-term perspective, what SchemaNode explores is not only how AI can call tools more efficiently, but how AI can obtain the structured capability to build and maintain complex software systems.

There are three different levels here:

- **Semantic layer**: provides common structures capable of describing objects, constraints, and capabilities in different domains.
- **Construction layer**: AI progressively constructs new semantic definitions and composite capabilities through introspection and workflow composition.
- **Execution layer**: hands the completed semantic definitions to the deterministic Runtime for execution.

This also forms a software construction route different from relying solely on the growth of model capability.

Complex tasks do not all have to be handed to a model with an oversized context and complex reasoning capability; they can be completed through task decomposition, semantic constraints, capability composition, and feedback correction.

Each AI node can be a local participant with clear boundaries, and the complexity is borne by the whole structure.

When the system can continuously extend semantic capabilities, compose new workflows, and maintain existing software through consistency mechanisms, AI-driven software construction is no longer just one-off code generation, but a process that can evolve continuously.

**What SchemaNode hopes to explore is enabling AI not only to use software, but also to understand the semantic structure of software and to continuously build and maintain software under explicit constraints.**

We have still only opened up a small part of this direction. The complete closed loop of the software factory, and more autonomous software construction capabilities, remain to be further practiced and explored.

Today's popular Multi-Agent frameworks (such as AutoGen and LangGraph) are mostly centered on "control flow" and "free-form conversation." SchemaNode's software factory model, by contrast, is centered on "data / semantic structures."

In our model, an Agent is not a lofty independent thinker, but a "micro-executor" on the assembly line that receives strongly typed inputs and returns strongly typed outputs. We do not rely on the long context and free-form memory of a large model; we rely on the Runtime's introspection APIs to give it precise, local information.

We believe that on the path toward AGI, a "reliable structured execution layer" and a "powerful probabilistic model" are equally important. This is exactly why we can call it a "low-level semantic kernel for AI."
