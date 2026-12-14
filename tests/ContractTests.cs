using System.Reflection;
using System.Runtime.CompilerServices;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Tests;

/// <summary>Pruebas contractuales obligatorias de contracts.md §6, puntos 1–3.</summary>
public class ContractTests
{
    [Fact]
    public void Core_DoesNotReferenceInfrastructureOrUi()
    {
        var references = typeof(TranslationRequest).Assembly
            .GetReferencedAssemblies()
            .Select(a => a.Name)
            .Where(n => n is not null)
            .ToArray();

        Assert.DoesNotContain("QTranslateNext.Infrastructure", references);
        Assert.DoesNotContain("QTranslateNext.App", references);
        Assert.DoesNotContain("Avalonia", references!);
        Assert.DoesNotContain("Avalonia.Base", references!);
        Assert.DoesNotContain("System.Windows.Forms", references!);
        Assert.DoesNotContain("PresentationFramework", references!);
    }

    [Fact]
    public void Infrastructure_DoesNotReferenceApp()
    {
        var references = typeof(Infrastructure.InfrastructureMarker).Assembly
            .GetReferencedAssemblies()
            .Select(a => a.Name)
            .Where(n => n is not null)
            .ToArray();

        Assert.DoesNotContain("QTranslateNext.App", references);
    }

    [Fact]
    public void Models_DoNotExposeMutableProperties()
    {
        var modelTypes = typeof(TranslationRequest).Assembly.GetTypes()
            .Where(t => t.Namespace == "QTranslateNext.Core.Models" && t.IsPublic && !t.IsEnum);

        foreach (var type in modelTypes)
        {
            // Solo propiedades declaradas: TranslationException hereda HelpLink mutable de Exception,
            // que no forma parte del contrato de modelos inmutables.
            foreach (var property in type.GetProperties(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var setter = property.SetMethod;
                var isInitOnly = setter is not null &&
                    setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit));

                Assert.True(setter is null || isInitOnly,
                    $"{type.Name}.{property.Name} no es de solo inicialización.");
            }

            Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.Instance));
        }
    }
}
