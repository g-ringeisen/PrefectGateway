using System.Reflection;
using WurthFrance.PrefectGateway.Infrastructure.Prefect;
using WurthFrance.PrefectGateway.Ui;

namespace WurthFrance.PrefectGateway.UnitTests.Architecture;

/// <summary>
/// Règle d'architecture : l'interface web n'appelle jamais Prefect directement. Tout accès passe par
/// <see cref="GuardedPrefectClient"/>, qui applique la garde (voir docs/architecture.md).
///
/// Ce test est un filet de sécurité, pas une preuve : il cherche, dans toutes les classes du projet Ui,
/// un champ, une propriété (dont les [Inject]), un paramètre ou une variable locale d'un type interdit.
/// La relecture de code reste nécessaire.
/// </summary>
public class UiArchitectureTests
{
    /// <summary>Types qui permettent de parler à Prefect sans passer par la garde.</summary>
    private static readonly Type[] Forbidden =
    [
        typeof(HttpMessageInvoker),   // HttpClient et ses dérivés
        typeof(HttpMessageHandler),
        typeof(IHttpClientFactory),
        typeof(PrefectAdminClient),   // client administrateur : voit tout
    ];

    [Fact]
    public void Ui_never_uses_an_http_client_or_the_admin_client()
    {
        var violations = FindForbiddenUsages(typeof(GatewayUi).Assembly);

        Assert.True(violations.Count == 0,
            "L'interface doit passer par GuardedPrefectClient. Usages interdits :\n" + string.Join("\n", violations));
    }

    [Fact]
    public void The_check_detects_a_forbidden_usage()
    {
        // Vérifie que le test ci-dessus ne passe pas « à vide ».
        var violations = FindForbiddenUsages(typeof(UiArchitectureTests).Assembly);

        Assert.Contains(violations, v => v.StartsWith(nameof(BadComponent)));
    }

    private sealed class BadComponent
    {
        public int CountDeployments()
        {
            using var client = new HttpClient();
            return client.DefaultRequestHeaders.Count();
        }
    }

    private static List<string> FindForbiddenUsages(Assembly assembly)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                                 | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var violations = new List<string>();

        foreach (var type in assembly.GetTypes())
        {
            void Check(Type? used, string where)
            {
                if (used is not null && IsForbidden(used))
                    violations.Add($"{type.Name} : {where} ({used.Name})");
            }

            Check(type.BaseType, "classe de base");
            foreach (var field in type.GetFields(all))
                Check(field.FieldType, $"champ {field.Name}");
            foreach (var property in type.GetProperties(all))
                Check(property.PropertyType, $"propriété {property.Name}");

            foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
            {
                foreach (var parameter in method.GetParameters())
                    Check(parameter.ParameterType, $"paramètre {parameter.Name} de {method.Name}");
                foreach (var local in method.GetMethodBody()?.LocalVariables ?? [])
                    Check(local.LocalType, $"variable locale de {method.Name}");
            }
        }
        return violations;
    }

    private static bool IsForbidden(Type type)
    {
        if (type.HasElementType)
            return IsForbidden(type.GetElementType()!);
        if (type.IsGenericType && type.GetGenericArguments().Any(IsForbidden))
            return true;
        return Forbidden.Any(f => f.IsAssignableFrom(type));
    }
}
