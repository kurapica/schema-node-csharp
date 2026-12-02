using SchemaNode.Attribute;
using SchemaNode.Property.Core;
using SchemaNode.Property.String;
using SchemaNode.Schema;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Scalar;

/// <summary>
/// Represents the string scalar value type
/// </summary>
[Meta<SchemaType>(NS_SYSTEM_STRING)]
[Meta<OfNodeKind>(NODE_KIND_STRING)]
public class String: IScalarType<string>;

/// <summary>
/// Represents the char scalar value type
/// </summary>
[Meta<SchemaType>(NS_SYSTEM_CHAR)]
[Meta<UpLimitString>(1)]
[Meta<LowLimitString>(1)]
[Meta<ClrEquivalent>(typeof(char))]
public class Char: String;

/// <summary>
/// Represents the GUID scalar value type
/// </summary>
[Meta<SchemaType>(NS_SYSTEM_GUID)]
[Meta<UpLimitString>(36)]
[Meta<LowLimitString>(36)]
public class Guid: String, IScalarType<System.Guid>;

/// <summary>
/// Represents the language scalar value type
/// </summary>
[Meta<SchemaType>(NS_SYSTEM_LANGUAGE)]
[Meta<UpLimitString>(LANGUAGE_MAX_LEN)]
public class Language: String;

/// <summary>
/// Represents the identifier scalar value type
/// </summary>
[Meta<SchemaType>(NS_SYSTEM_IDENTIFIER)]
[Meta<UpLimitString>(PRIMARY_KEY_MAX_LEN)]
public class Identifier: String;

/// <summary>
/// Represents the prompt for AI
/// </summary>
[Meta<SchemaType>(NS_SYSTEM_PROMPT)]
public class Prompt: String;