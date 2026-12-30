using Quartz;
using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Data;
using SchemaNode.Enum;
using SchemaNode.Node;
using SchemaNode.Property.Common;
using SchemaNode.Property.Core;
using SchemaNode.Property.Function;
using SchemaNode.Property.String;
using SchemaNode.Relation;
using SchemaNode.Runtime;
using SchemaNode.Scalar;
using SchemaNode.Schema;
using SchemaNode.Struct;
using SchemaNode.Utility;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using static SchemaNode.Utility.AppConstant;
using static SchemaNode.Utility.Constant;
using AppType = SchemaNode.Runtime.AppType;
using ArrayType = SchemaNode.Runtime.ArrayType;
using DecimalType = SchemaNode.Runtime.DecimalType;
using EnumType = SchemaNode.Runtime.EnumType;
using IntType = SchemaNode.Runtime.IntType;
using StructType = SchemaNode.Runtime.StructType;

// ReSharper disable InconsistentNaming
// ReSharper disable UnusedMember.Global

namespace SchemaNode.Function;

/// <summary>
/// The system.data api for application-level data operations
/// </summary>
[Meta<SchemaType>(NS_SYSTEM_DATA_APP)]
public static class SystemAppData
{
    #region Get single Application Data

    /// <summary>
    /// Gets the app data with full primary keys
    /// </summary>
    [Meta<ServerOnly>(true)]
    [Meta<SourceTrack>(true)]
    [Relation<EntrySource, Assign>($"{nameof(field)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfields)}", $"@{nameof(app)}.{nameof(CallArg.Value)}")]
    [Relation<AccessValueTypeProvider, Assign>($"{nameof(field)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfieldtype)}", $"@{nameof(app)}.{nameof(CallArg.Value)}", NODE_SELF, true)]
    [Relation<AccessEntryConsumer, Assign>($"{nameof(field)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_TYPE}.{nameof(Reflect.Type.isassignableto)}", NODE_SELF, false, $"@{FUNC_RETURN}")]
    [Relation<ParamsList, Call>($"{nameof(args)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfieldprimaries)}", $"@{nameof(app)}.{nameof(CallArg.Value)}", $"@{nameof(field)}.{nameof(CallArg.Value)}")]
    public static async Task<T?> get<T>(
        SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.AppType))] string app,
        [Meta<SchemaType>(typeof(Identifier))] string field,
        params object?[] args)
    {
        // Fix argument error
        if (args is [object[] o]) args = o;
        
        // get the app field type
        AppType? appType = !string.IsNullOrEmpty(app) ? await context.GetAppTypeAsync(app).ConfigureAwait(false) : null;
        AppFieldType? fieldType = appType?.GetField(field);
        if (fieldType is null || !(fieldType.EnableDynamicTable || fieldType.IsForeignView)) return default;

        ArrayType? arrType = fieldType.ValueType as ArrayType;
        var keys = arrType?.Primary ?? [];

        // full primary key contains
        if (keys.Count != args.Length) return default;

        // Check the app access is contained, only allow access in the same app or system depth app
        Access? access = context.GetContextItem<Access>();
        if ((access == null || !string.Equals(app, access.App, StringComparison.OrdinalIgnoreCase)) && appType!.ScopeType != AppScopeType.SystemLevel)
            return default;

        // get the key type
        AppSchemaDataFilter? filter = null;
        var keyValues = new List<IValueAccess>[keys.Count];
        for (int i = 0; i < keys.Count; i++)
        {
            var keyType = (arrType!.Element as StructType)?.GetField(keys[i])?.Type;
            var valueNode = keyType?.Create(context, args[i]);
            if (valueNode == null || valueNode.IsEmpty) return default;

            if (keyType is EnumType { Cascade: { Length: > 1 } } enumType &&
                fieldType.Filters != null &&
                fieldType.Filters.Any(f =>
                    f.Filter.Equals(keys[i], StringComparison.OrdinalIgnoreCase) &&
                    f.Resolve == FieldFilterResolve.CascadeParent))
            {
                var enumAccess = await enumType.GetEnumEntryAccessAsync(context, valueNode.GetValue<string>()!).ConfigureAwait(false);
                if (enumAccess.Length == 0) return default;
                keyValues[i] = enumAccess.Where(a => !string.IsNullOrWhiteSpace(a.Entry?.Value))
                    .Select(a => keyType.Create(context, a.Entry!.Value)).ToList();
            }
            else
            {
                keyValues[i] = [valueNode];
            }

            // filter
            var keyFilter = keyValues[i].Count > 1
                ? new AppSchemaDataFilterBinary(LogicType.Contains,
                    new AppSchemaDataFilterValue(keyValues[i]),
                    new AppSchemaDataFilterField(keys[i]))
                : new AppSchemaDataFilterBinary(LogicType.Equal,
                    new AppSchemaDataFilterField(keys[i]),
                    new AppSchemaDataFilterValue(keyValues[i][0]));

            filter = filter == null
                ? keyFilter
                : new AppSchemaDataFilterBinary(LogicType.AndAlso, filter, keyFilter);
        }

        var (value, _) = await context.GetAppFieldDataAsync(fieldType, keys.Count == 0 ? AppSchemaDataResult.First : AppSchemaDataResult.List, filter).ConfigureAwait(false);
        var result = value;
        if (keys.Count > 0)
        {
            if (value is not ArrayNode { Count: > 0 } arr) return default;

            // find the contains item
            StructNode[] items = arr.OfType<StructNode>().ToArray();
            for (int i = 0; i < keyValues.Length; i++)
            {
                if (keyValues[i].Count == 1) continue;

                // contains the last
                for (int j = keyValues[i].Count - 1; j >= 0; j--)
                {
                    var key = keyValues[i][j];
                    if (!items.Any(n => n.GetAccessValue(keys[i]) is { } f && key.Equals(f))) continue;
                    items = items.Where(n => n.GetAccessValue(keys[i]) is { } f && key.Equals(f)).ToArray();
                    break;
                }
            }
            result = items.LastOrDefault();
        }
        return result is { IsEmpty: false } ? result.GetValue<T>() : default;
    }

    #endregion

    #region Get Application Data For field

    /// <summary>
    /// Gets the application data for field if single value
    /// </summary>
    [Meta<ServerOnly>(true)]
    [Meta<SourceTrack>(true)]
    [Relation<EntrySource, Assign>($"{nameof(field)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfields)}", $"@{nameof(app)}.{nameof(CallArg.Value)}")]
    [Relation<EntrySource, Assign>($"{nameof(dataField)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfieldentries)}", $"@{nameof(app)}.{nameof(CallArg.Value)}", $"@{nameof(field)}.{nameof(CallArg.Value)}", true, NODE_SELF)]
    [Relation<AccessValueTypeProvider, Assign>($"{nameof(dataField)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfieldtype)}", $"@{nameof(app)}.{nameof(CallArg.Value)}", $"@{nameof(field)}.{nameof(CallArg.Value)}", true, NODE_SELF)]
    [Relation<AccessEntryConsumer, Assign>($"{nameof(dataField)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_TYPE}.{nameof(Reflect.Type.isassignableto)}", NODE_SELF, false, $"@{FUNC_RETURN}")]
    [Relation<ParamsList, Call>($"{nameof(args)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfieldprimaries)}", $"@{nameof(app)}.{nameof(CallArg.Value)}", $"@{nameof(field)}.{nameof(CallArg.Value)}")]
    public static async Task<T?> getfield<T>(
        SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.AppType))] string app,
        [Meta<SchemaType>(typeof(Identifier))] string field,
        string dataField,
        params object?[] args)
    {
        var result = await get<IValueAccess>(context, app, field, args).ConfigureAwait(false);
        var f = (result as StructNode)?.GetAccessValue(dataField);
        return f != null ? f.GetValue<T>() : default(T?);
    }

    #endregion

    #region Data Entry Access

    /// <summary>
    /// Gets the entry access from an application field, this is function build for test now
    /// </summary>
    [Meta<ServerOnly>(true)]
    [Meta<NoCache>(true)]
    [Meta<SourceTrack>(true)]
    [Relation<EntrySource, Assign>($"{nameof(field)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfields)}", $"@{nameof(app)}.{nameof(CallArg.Value)}")]
    [Relation<EntrySource, Assign>($"{nameof(key)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfieldentries)}", $"@{nameof(app)}.{nameof(CallArg.Value)}", $"@{nameof(field)}.{nameof(CallArg.Value)}", true, NODE_SELF)]
    [Relation<AccessValueTypeProvider, Assign>($"{nameof(key)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfieldtype)}", $"@{nameof(app)}.{nameof(CallArg.Value)}", $"@{nameof(field)}.{nameof(CallArg.Value)}", true, NODE_SELF)]
    [Relation<AccessEntryConsumer, Assign>($"{nameof(key)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_TYPE}.{nameof(Reflect.Type.isassignableto)}", NODE_SELF, false, NS_SYSTEM_STRING)]
    [Relation<EntrySource, Assign>($"{nameof(display)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfieldentries)}", $"@{nameof(app)}.{nameof(CallArg.Value)}", $"@{nameof(field)}.{nameof(CallArg.Value)}", true, NODE_SELF)]
    [Relation<AccessValueTypeProvider, Assign>($"{nameof(display)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfieldtype)}", $"@{nameof(app)}.{nameof(CallArg.Value)}", $"@{nameof(field)}.{nameof(CallArg.Value)}", true, NODE_SELF)]
    [Relation<AccessEntryConsumer, Assign>($"{nameof(display)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_TYPE}.{nameof(Reflect.Type.isassignableto)}", NODE_SELF, false, NS_SYSTEM_STRING, NS_SYSTEM_LOCALE_STRING)]
    public static async Task<EntryAccess<T>[]> toentryaccess<T>(
        SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.AppType))] string app,
        [Meta<SchemaType>(typeof(Identifier))] string field,
        [Meta<SchemaType>(typeof(Identifier))] string key,
        [Meta<SchemaType>(typeof(Identifier))] string? display = null,
        [Meta<InVisible>(true)] string? path = null,
        [Meta<InVisible>(true)][Meta<EntryRoot>(true)] string? root = null) where T : notnull
    {
        // Check app field
        AppType? appType = !string.IsNullOrWhiteSpace(app) ? await context.GetAppTypeAsync(app) : null;
        AppFieldType? fieldType = appType?.GetField(field);
        if (fieldType is null || !(fieldType.EnableDynamicTable || fieldType.IsForeignView)) return [];

        // Check the app access is contained, only allow access in the same app or system depth app
        Access? access = context.GetContextItem<Access>();
        if ((access == null || !string.Equals(app, access.App, StringComparison.OrdinalIgnoreCase)) && appType!.ScopeType != AppScopeType.SystemLevel)
            return [];

        // Check key & display
        var valueType = fieldType.ValueType;
        if (valueType is ArrayType arrayType) valueType = arrayType.Element;
        if (valueType is not StructType structType) return [];
        var keyField = structType.GetField(key);
        var displayField = display != null ? structType.GetField(display) : null;
        if (keyField?.Type is null || !keyField.Type.IsAssignableTo(context.System.String)) return [];
        if (displayField is not null && (displayField.Type is null || !(displayField.Type.IsAssignableTo(context.System.String) || displayField.Type.IsAssignableTo(context.System.LocaleString)))) return [];

        // Check if there a self reference
        var relation = structType.GetRelations().FirstOrDefault(r => 
            r.ForProperty<EntrySource>() && r.Process is AssignProcess assign && assign.TryGetValue(out FuncCall? value) && 
            value!.Func.StartsWith($"{NS_SYSTEM_DATA_APP}.{nameof(toentryaccess)}", StringComparison.OrdinalIgnoreCase) &&
            value.Args is { Length: > 3 } &&
            app.Equals(value.Args[0].Value?.ToValue<string>(), StringComparison.OrdinalIgnoreCase) &&
            field.Equals(value.Args[1].Value?.ToValue<string>(), StringComparison.OrdinalIgnoreCase) &&
            key.Equals(value.Args[2].Value?.ToValue<string>(), StringComparison.OrdinalIgnoreCase));

        if (relation is null)
        {
            // Single level
            var (result, _) = await context.GetAppFieldDataAsync(fieldType, AppSchemaDataResult.List).ConfigureAwait(false);
            if (result is ArrayNode values)
            {
                List<Entry<T>> children = [];
                foreach (var value in values)
                    if (getAccess(value) is { } a) children.Add(a);

                return [new EntryAccess<T>
                {
                    Children = children.ToArray()
                }];
            }
        }
        else
        {
            // working first, performace later
            root ??= "";
            path = string.IsNullOrWhiteSpace(path) ? root : path;
            List<EntryAccess<T>> accesses = [];

            do
            {
                Entry<T>? rootAccess = null;
                string? parent = null;
                if (!string.IsNullOrWhiteSpace(path))
                {
                    (var entity, _) = await context.GetAppFieldDataAsync(fieldType, AppSchemaDataResult.First, new AppSchemaDataFilterBinary(LogicType.Equal, new AppSchemaDataFilterField(key), new AppSchemaDataFilterValue(path))).ConfigureAwait(false);
                    if (entity is ArrayNode arr) entity = arr.FirstOrDefault();
                    rootAccess = getAccess(entity);
                    if (rootAccess is null) return [];
                    parent = entity?.GetAccessValue(relation.Target)?.GetValue<string>();
                }

                // Children
                (var children, _) = await context.GetAppFieldDataAsync(fieldType, AppSchemaDataResult.List, string.IsNullOrWhiteSpace(path)
                    ? new AppSchemaDataFilterUnary(LogicType.IsNull, new AppSchemaDataFilterField(relation.Target))
                    : new AppSchemaDataFilterBinary(LogicType.Equal, new AppSchemaDataFilterField(relation.Target), new AppSchemaDataFilterValue(path))).ConfigureAwait(false);

                List<Entry<T>> subEntries = [];
                if (children is ArrayNode childArr && childArr.Count > 0)
                {
                    subEntries = [];
                    foreach (var item in childArr)
                        if (getAccess(item) is { } a)
                            subEntries.Add(a);
                    if (rootAccess is not null)
                        rootAccess.HasChildren = true;
                }

                if (accesses.Count > 0 && rootAccess is not null && rootAccess.HasChildren == true)
                {
                    var exist = accesses.First().Children?.FirstOrDefault(c => object.Equals(c.Value, rootAccess.Value));
                    if (exist is not null) exist.HasChildren = true;
                }
                else
                {
                    // Check for children
                    foreach(var c in subEntries)
                    {
                        (var e, _) = await context.GetAppFieldDataAsync(fieldType, AppSchemaDataResult.Exist, new AppSchemaDataFilterBinary(LogicType.Equal, new AppSchemaDataFilterField(relation.Target), new AppSchemaDataFilterValue(c.Value))).ConfigureAwait(false);
                        if (e != null && e.TryGetValue(out bool? exist) && exist == true){
                            c.HasChildren = true;
                        }
                    }
                }

                accesses.Insert(0, new EntryAccess<T>
                {
                    Entry = rootAccess,
                    Children = subEntries.ToArray()
                });

                if (root.Equals(path, StringComparison.OrdinalIgnoreCase)) break;
                path = parent;
            }
            while (!string.IsNullOrWhiteSpace(path));
            return accesses.ToArray();
        }

        return [];

        Entry<T>? getAccess(IValueAccess? access)
        {
            var k = access?.GetAccessValue(key);
            if (k != null && k.TryGetValue<T>(out T? v) && v != null)
            {
                var e = new Entry<T> { Value = v };
                var d = !string.IsNullOrWhiteSpace(display) ? access?.GetAccessValue(display) : null;
                if (d != null && d.TryGetValue(out LocaleString? s) && s != null)
                {
                    e.SetProperty<Display, LocaleString>(s);
                }
                else if(d != null && d.TryGetValue(out string? ds) && ds != null)
                {
                    e.SetProperty<Display, LocaleString>(ds);
                }
                else
                {
                    e.SetProperty<Display, LocaleString>(k.ToString());
                }
                return e;
            }
            return null;
        }
    }

    #endregion

    #region Data Source

    /// <summary>
    /// Generate a data source for the app field, waiting for query, the codes won't be execution unless use it in wrong way
    /// </summary>
    [Meta<ServerOnly>(true)]
    [Meta<SourceTrack>(true)]
    [Relation<EntrySource, Assign>($"{nameof(field)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfields)}", $"@{nameof(app)}.{nameof(CallArg.Value)}")]
    [Relation<AccessValueTypeProvider, Assign>($"{nameof(field)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfieldtype)}", $"@{nameof(app)}.{nameof(CallArg.Value)}", NODE_SELF)]
    [Relation<AccessEntryConsumer, Assign>($"{nameof(field)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_TYPE}.{nameof(Reflect.Type.isassignableto)}", NODE_SELF, false, $"@{FUNC_RETURN}")]
    public static async Task<ArrayNode> getdatasource(
        SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.AppType))] string app,
        [Meta<SchemaType>(typeof(Identifier))] string field)
    {
        AppType? appType = !string.IsNullOrEmpty(app)
            ? await context.GetAppTypeAsync(app).ConfigureAwait(false)
            : null;

        AppFieldType? fieldType = appType?.GetField(field);
        if (fieldType?.ValueType == null) throw new InvalidOperationException($"The field {field} not found in the app {app}.");
        if (fieldType.ValueType is not ArrayType) throw new InvalidOperationException($"The field {field} type is not array type in the app {app}.");
        return new ArrayNode(context, fieldType.ValueType);
    }

    #endregion

    #region Write App Data

    /// <summary>
    /// Incr the app field data
    /// </summary>
    [Meta<ServerOnly>(true)]
    [Meta<SourceTrack>(true)]
    [Meta<SideEffect>(true)]
    [Meta<WorkflowOnly>(true)]
    [Relation<Default, Call>($"{nameof(app)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", APP_PROVIDER)]
    [Relation<EntrySource, Assign>($"{nameof(field)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfields)}", $"@{nameof(app)}.{nameof(CallArg.Value)}")]
    [Relation<AccessValueTypeProvider, Assign>($"{nameof(field)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfieldtype)}", $"@{nameof(app)}.{nameof(CallArg.Value)}", NODE_SELF, true)]
    [Relation<AccessEntryConsumer, Assign>($"{nameof(field)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_TYPE}.{nameof(Reflect.Type.isassignableto)}", NODE_SELF, true, $"@{nameof(data)}.{nameof(CallArg.Type)}")]
    public static async Task<JsonNode?> incr<T>(
        SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.AppType))] string app,
        [Meta<SchemaType>(typeof(Identifier))] string field,
        T data,
        bool raiseEvent = false
    )
    {
        AppType? appType = !string.IsNullOrEmpty(app) ? await context.GetAppTypeAsync(app).ConfigureAwait(false) : null;
        if (appType == null) return null;

        Access? access = context.GetContextItem<Access>();
        string? target = access?.Target;

        // Check the app access is contained, only allow access in the same app or system depth app
        if ((access == null || !string.Equals(app, access.App, StringComparison.OrdinalIgnoreCase)) && appType.ScopeType != AppScopeType.SystemLevel) return null;
        if (string.IsNullOrEmpty(target) && appType.ScopeType != AppScopeType.SystemLevel) return null;

        AppFieldType? fieldType = appType.GetField(field);
        if (fieldType == null 
            || fieldType.ValueType is EnumType 
            || fieldType.ValueType is ScalarType and not IntType and not DecimalType 
            || fieldType.ValueType is StructType s && !s.GetFields().Any(f => f.Type is IntType or DecimalType)
            || fieldType.ValueType is ArrayType a && (a.Element is not StructType || a.Primary == null || a.Primary.Count == 0)
            ) return null;

        var dataNode = fieldType.ValueType?.Create(context, data);
        if (dataNode == null || dataNode.IsEmpty) return null;

        using var stack = context.StackAccess(appType.Name, target);
        await context.BeginTransactionAsync().ConfigureAwait(false);
        var origin = await context.GetAppFieldDataAsync(fieldType, dataNode, forUpdate: true).ConfigureAwait(false);
        if (origin == null) goto ROLLBACK;

        switch (fieldType.ValueType)
        {
            case ScalarType:
                {
                    if (dataNode is not IntNode and not DecimalNode) goto ROLLBACK;
                    if (dataNode is IntNode)
                        origin = fieldType.ValueType.Create(context,
                            (origin is { IsEmpty: false } ? origin.GetValue<long>() : 0m) +
                            (dataNode is { IsEmpty: false } ? dataNode.GetValue<long>() : 0m)
                        );
                    else if (dataNode is DecimalNode)
                        origin = fieldType.ValueType.Create(context,
                            (origin is { IsEmpty: false } ? origin.GetValue<decimal>() : 0m) +
                            (dataNode is { IsEmpty: false } ? dataNode.GetValue<decimal>() : 0m)
                        );
                    else
                        goto ROLLBACK;
                    break;
                }
            case StructType @struct:
                {
                    if (dataNode is not StructNode structData || origin is not StructNode originStruct) goto ROLLBACK;
                    foreach (var fld in @struct.GetFields())
                    {
                        var orgFld = originStruct.GetAccessValue(fld.Name);
                        var dataFld = structData.GetAccessValue(fld.Name);

                        if (orgFld?.Type is DecimalType && dataFld?.Type is DecimalType)
                        {
                            decimal orgVal = orgFld is { IsEmpty: false } ? orgFld.GetValue<decimal>() : 0m;
                            decimal dataVal = dataFld is { IsEmpty: false } ? dataFld.GetValue<decimal>() : 0m;
                            originStruct[fld.Name] = fld.Type?.Create(context, orgVal + dataVal);
                        }
                        else if (orgFld?.Type is IntType && dataFld?.Type is IntType)
                        {
                            long orgVal = orgFld is { IsEmpty: false } ? orgFld.GetValue<long>() : 0L;
                            long dataVal = dataFld is { IsEmpty: false } ? dataFld.GetValue<long>() : 0L;
                            originStruct[fld.Name] = fld.Type?.Create(context, orgVal + dataVal);
                        }
                    }
                    break;
                }
            case ArrayType arrType:
                {
                    if (dataNode is not ArrayNode arrayData || origin is not ArrayNode originArray) goto ROLLBACK;
                    Dictionary<string, StructNode> arrDict = new();
                    foreach(var i in arrayData)
                    {
                        var ditem = (StructNode)i;
                        string? pkey = arrType.GetPrimaryKey(ditem);
                        if (pkey != null)
                        {
                            arrDict[pkey] = ditem;
                        }
                    }
                    StructType arrStruct = arrType.Element as StructType 
                        ?? throw new InvalidOperationException("Array element type is not struct type.");
                    foreach (var i in originArray)
                    {
                        var oitem = (StructNode)i;
                        string? pkey = arrType.GetPrimaryKey(oitem);
                        if (pkey != null && arrDict.TryGetValue(pkey, out StructNode? ditem))
                        {
                            foreach (var fld in arrStruct.GetFields())
                            {
                                var orgFld = oitem.GetAccessValue(fld.Name);
                                var dataFld = ditem.GetAccessValue(fld.Name);

                                if (orgFld?.Type is DecimalType && dataFld?.Type is DecimalType)
                                {
                                    decimal orgVal = orgFld is { IsEmpty: false } ? orgFld.GetValue<decimal>() : 0m;
                                    decimal dataVal = dataFld is { IsEmpty: false } ? dataFld.GetValue<decimal>() : 0m;
                                    oitem[fld.Name] = fld.Type?.Create(context, orgVal + dataVal);
                                }
                                else if (orgFld?.Type is IntType && dataFld?.Type is IntType)
                                {
                                    long orgVal = orgFld is { IsEmpty: false } ? orgFld.GetValue<long>() : 0L;
                                    long dataVal = dataFld is { IsEmpty: false } ? dataFld.GetValue<long>() : 0L;
                                    oitem[fld.Name] = fld.Type?.Create(context, orgVal + dataVal);
                                }
                            }
                        }
                    }
                    break;
                }
        }

        await context.SaveFieldDataAsync(fieldType, origin.ToJson()).ConfigureAwait(false);
        await context.CommitTransactionAsync(!raiseEvent).ConfigureAwait(false);
        return (origin is ArrayNode { Count: < 2 } arrayNode ? arrayNode.FirstOrDefault() : origin)?.ToJson();

    ROLLBACK:
        await context.RollbackTransactionAsync().ConfigureAwait(false);
        return null;
    }

    /// <summary>
    /// Save the app field data
    /// </summary>
    /// <param name="context">The schema context</param>
    /// <param name="app">The application</param>
    /// <param name="field">The field</param>
    /// <param name="data">The data</param>
    /// <param name="onlyAdd">Only add no update</param>
    /// <param name="raiseEvent">Whether raise event</param>
    /// <param name="overrides">Override existed columns</param>
    /// <returns></returns>
    [Meta<ServerOnly>(true)]
    [Meta<SourceTrack>(true)]
    [Meta<SideEffect>(true)]
    [Meta<WorkflowOnly>(true)]
    [Relation<Default, Call>($"{nameof(app)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_INTRINSIC}.{nameof(SystemIntrinsic.assign)}", APP_PROVIDER)]
    [Relation<EntrySource, Assign>($"{nameof(field)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfields)}", $"@{nameof(app)}.{nameof(CallArg.Value)}")]
    [Relation<AccessValueTypeProvider, Assign>($"{nameof(field)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_APP}.{nameof(SystemReflectApp.getappfieldtype)}", $"@{nameof(app)}.{nameof(CallArg.Value)}", NODE_SELF, true)]
    [Relation<AccessEntryConsumer, Assign>($"{nameof(field)}.{nameof(CallArg.Value)}", $"{NS_SYSTEM_SCHEMA_REFLECT_TYPE}.{nameof(Reflect.Type.isassignableto)}", NODE_SELF, true, $"@{nameof(data)}.{nameof(CallArg.Type)}")]
    public static async Task<bool> save<T>(
        SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.AppType))] string app,
        [Meta<SchemaType>(typeof(Identifier))] string field,
        T data,
        bool onlyAdd,
        bool raiseEvent = false,
        params string[] overrides
    )
    {
        AppType? appType = !string.IsNullOrEmpty(app) ? await context.GetAppTypeAsync(app).ConfigureAwait(false): null;
        if (appType == null) return false;

        Access? access = context.GetContextItem<Access>();
        string? target = access?.Target;

        // Check the app access is contained, only allow access in the same app or system depth app
        if ((access == null || !string.Equals(app, access.App, StringComparison.OrdinalIgnoreCase)) && appType.ScopeType != AppScopeType.SystemLevel) return false;
        if (string.IsNullOrEmpty(target) && appType.ScopeType != AppScopeType.SystemLevel) return false;

        AppFieldType? fieldType = appType.GetField(field);
        if (fieldType == null) return false;
        
        var dataNode = await fieldType.ValidateDataAsync(context, data).ConfigureAwait(false);
        if (dataNode == null || dataNode.IsEmpty || !dataNode.IsValid) return false;
        
        using var stack = context.StackAccess(app, target);

        await context.BeginTransactionAsync().ConfigureAwait(false);
        await context.SaveFieldDataAsync(fieldType, dataNode, onlyAdd: onlyAdd, overrides: overrides).ConfigureAwait(false);
        await context.CommitTransactionAsync(!raiseEvent).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Delete the data
    /// </summary>
    /// <param name="context"></param>
    /// <param name="app"></param>
    /// <param name="field"></param>
    /// <param name="data"></param>
    /// <param name="raiseEvent"></param>
    /// <returns></returns>
    [Meta<ServerOnly>(true)]
    [Meta<SourceTrack>(true)]
    [Meta<SideEffect>(true)]
    [Meta<WorkflowOnly>(true)]
    public static async Task<bool> delete<T>(
        SchemaContext context,
        [Meta<SchemaType>(typeof(Schema.AppType))] string app,
        [Meta<SchemaType>(typeof(Identifier))] string field,
        T data,
        bool raiseEvent = false
    )
    {
        AppType? appType = !string.IsNullOrEmpty(app) ? await context.GetAppTypeAsync(app).ConfigureAwait(false) : null;
        if (appType == null) return false;

        Access? access = context.GetContextItem<Access>();
        string? target = access?.Target;

        // Check the app access is contained, only allow access in the same app or system depth app
        if ((access == null || !string.Equals(app, access.App, StringComparison.OrdinalIgnoreCase)) && appType.ScopeType != AppScopeType.SystemLevel) return false;
        if (string.IsNullOrEmpty(target) && appType.ScopeType != AppScopeType.SystemLevel) return false;

        AppFieldType? fieldType = appType.GetField(field);
        if (fieldType == null) return false;

        var dataNode = await fieldType.ValidateDataAsync(context, data).ConfigureAwait(false);
        if (dataNode == null || dataNode.IsEmpty || !dataNode.IsValid) return false;

        using var stack = context.StackAccess(app, target);

        await context.BeginTransactionAsync().ConfigureAwait(false);
        if (fieldType.ValueType is ArrayType { Primary: { Count: > 0 }})
            await context.DeleteFieldListDataAsync(fieldType, dataNode).ConfigureAwait(false);
        else
            await context.SaveFieldDataAsync(fieldType, (JsonNode?)null).ConfigureAwait(false);
        await context.CommitTransactionAsync(!raiseEvent).ConfigureAwait(false);
        return true;
    }

    #endregion
}