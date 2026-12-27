using System.Reflection;
using Acornima.Ast;

namespace POE2Radar.Overlay.Scripting;

internal static class ScriptApiValidator
{
    private readonly record struct MethodArity(int MinArgs, int MaxArgs, bool HasParams);

    private static readonly Lazy<Dictionary<string, Dictionary<string, List<MethodArity>>>> HostSignatures =
        new(BuildHostSignatures, LazyThreadSafetyMode.ExecutionAndPublication);

    private static Dictionary<string, Dictionary<string, List<MethodArity>>> BuildHostSignatures()
    {
        var namespaces = new (string JsName, Type ClrType)[]
        {
            ("game", typeof(GameApi)),
            ("player", typeof(PlayerApi)),
            ("world", typeof(WorldApi)),
            ("nav", typeof(NavApi)),
            ("combat", typeof(CombatApi)),
            ("input", typeof(InputApi)),
            ("ui", typeof(UiApi)),
            ("quest", typeof(QuestApi)),
            ("build", typeof(BuildApi)),
            ("loot", typeof(LootApi)),
            ("mission", typeof(MissionApi)),
            ("script", typeof(ScriptMetaApi)),
        };

        var table = new Dictionary<string, Dictionary<string, List<MethodArity>>>(StringComparer.Ordinal);
        foreach (var (jsName, clrType) in namespaces)
        {
            var methods = new Dictionary<string, List<MethodArity>>(StringComparer.OrdinalIgnoreCase);
            foreach (var mi in clrType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (mi.IsSpecialName || mi.DeclaringType == typeof(object))
                    continue;
                var ps = mi.GetParameters();
                var hasParams = ps.Length > 0 && ps[^1].IsDefined(typeof(ParamArrayAttribute), inherit: false);
                var minArgs = 0;
                for (int i = 0; i < ps.Length; i++)
                {
                    var isParamsElem = hasParams && i == ps.Length - 1;
                    if (!ps[i].HasDefaultValue && !ps[i].IsOptional && !isParamsElem)
                        minArgs++;
                }
                var maxArgs = hasParams ? int.MaxValue : ps.Length;
                if (!methods.TryGetValue(mi.Name, out var list))
                {
                    list = new List<MethodArity>(2);
                    methods[mi.Name] = list;
                }
                list.Add(new MethodArity(minArgs, maxArgs, hasParams));
            }
            table[jsName] = methods;
        }
        return table;
    }

    public static ScriptSyntaxCheck? ValidateHostApiCalls(Acornima.Ast.Program program)
    {
        var shadowed = CollectDeclaredIdentifiers(program);
        return Walk(program, shadowed);
    }

    private static HashSet<string> CollectDeclaredIdentifiers(Node root)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<Node>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            switch (node)
            {
                case VariableDeclarator vd when vd.Id is Identifier vid:
                    names.Add(vid.Name);
                    break;
                case FunctionDeclaration fd:
                    if (fd.Id is Identifier fid) names.Add(fid.Name);
                    AddParams(fd.Params, names);
                    break;
                case FunctionExpression fe:
                    if (fe.Id is Identifier feid) names.Add(feid.Name);
                    AddParams(fe.Params, names);
                    break;
                case ArrowFunctionExpression afe:
                    AddParams(afe.Params, names);
                    break;
            }
            foreach (var child in node.ChildNodes)
            {
                if (child is not null)
                    stack.Push(child);
            }
        }
        return names;
    }

    private static void AddParams(NodeList<Node> parameters, HashSet<string> names)
    {
        for (int i = 0; i < parameters.Count; i++)
        {
            if (parameters[i] is Identifier id)
                names.Add(id.Name);
            else if (parameters[i] is AssignmentPattern { Left: Identifier aid })
                names.Add(aid.Name);
            else if (parameters[i] is RestElement { Argument: Identifier rid })
                names.Add(rid.Name);
        }
    }

    private static ScriptSyntaxCheck? Walk(Node root, HashSet<string> shadowed)
    {
        var sigs = HostSignatures.Value;
        var stack = new Stack<Node>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node is CallExpression call
                && call.Callee is MemberExpression { Computed: false, Object: Identifier objId, Property: Identifier propId }
                && !shadowed.Contains(objId.Name)
                && sigs.TryGetValue(objId.Name, out var nsMethods))
            {
                var loc = call.Location.Start;
                if (!nsMethods.TryGetValue(propId.Name, out var overloads))
                {
                    return new ScriptSyntaxCheck(
                        false,
                        loc.Line,
                        loc.Column,
                        $"Unknown host API method '{objId.Name}.{propId.Name}'");
                }

                var hasSpread = false;
                for (int i = 0; i < call.Arguments.Count; i++)
                {
                    if (call.Arguments[i] is SpreadElement)
                    {
                        hasSpread = true;
                        break;
                    }
                }

                if (!hasSpread)
                {
                    var argCount = call.Arguments.Count;
                    var arityMatch = false;
                    for (int i = 0; i < overloads.Count; i++)
                    {
                        if (argCount >= overloads[i].MinArgs && argCount <= overloads[i].MaxArgs)
                        {
                            arityMatch = true;
                            break;
                        }
                    }
                    if (!arityMatch)
                    {
                        var expected = string.Join(" or ", overloads.Select(o =>
                            o.HasParams ? $"{o.MinArgs}+" : (o.MinArgs == o.MaxArgs ? $"{o.MinArgs}" : $"{o.MinArgs}..{o.MaxArgs}")));
                        return new ScriptSyntaxCheck(
                            false,
                            loc.Line,
                            loc.Column,
                            $"Invalid argument count for '{objId.Name}.{propId.Name}': got {argCount}, expected {expected}");
                    }
                }
            }

            foreach (var child in node.ChildNodes)
            {
                if (child is not null)
                    stack.Push(child);
            }
        }
        return null;
    }
}
