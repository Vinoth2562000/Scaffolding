// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.DotNet.Scaffolding.Shared.Project;
using Microsoft.DotNet.Scaffolding.Shared.ProjectModel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.VisualStudio.Web.CodeGeneration;
using Microsoft.VisualStudio.Web.CodeGeneration.DotNet;
using Microsoft.VisualStudio.Web.CodeGeneration.EntityFrameworkCore;
using Microsoft.VisualStudio.Web.CodeGeneration.Templating;
using Microsoft.VisualStudio.Web.CodeGeneration.Templating.Compilation;
using Microsoft.VisualStudio.Web.CodeGenerators.Mvc.Controller;
using Microsoft.VisualStudio.Web.CodeGenerators.Mvc.Razor;
using Xunit;

namespace Microsoft.VisualStudio.Web.CodeGenerators.Mvc
{
    public class IncludeTemplateTests
    {
        public static IEnumerable<object[]> IncludeTemplates()
        {
            foreach (var templateRoot in new[] { "legacy", "net8" })
            {
                foreach (var modelName in new[] { "Property", "Product", "Class" })
                {
                    yield return new object[] { templateRoot, "Controller", modelName };
                    foreach (var page in new[] { "List", "Details", "Edit", "Delete" })
                    {
                        yield return new object[] { templateRoot, Path.Combine("Bootstrap4", page + "PageModel.cshtml"), modelName };
                    }
                    yield return new object[] { templateRoot, Path.Combine("Bootstrap5", "ListPageModel.cshtml"), modelName };
                }
            }
        }

        [Theory]
        [MemberData(nameof(IncludeTemplates))]
        public async Task NavigationIncludesUseValidLambdaIdentifiers(string templateRoot, string templateName, string modelName)
        {
            var repository = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(repository.FullName, "All.sln")))
            {
                repository = repository.Parent ?? throw new DirectoryNotFoundException("Could not locate All.sln.");
            }

            var root = templateRoot == "legacy"
                ? Path.Combine(repository.FullName, "src", "Scaffolding", "VS.Web.CG.Mvc", "Templates")
                : Path.Combine(repository.FullName, "src", "dotnet-scaffolding", "dotnet-scaffold", "AspNet", "Templates", "net8.0");
            var isController = templateName == "Controller";
            var path = isController
                ? Path.Combine(root, templateRoot == "legacy" ? "ControllerGenerator" : "EfController", "MvcControllerWithContext.cshtml")
                : Path.Combine(root, templateRoot == "legacy" ? "RazorPageGenerator" : "RazorPages", templateName);

            var builder = new ModelBuilder(new ConventionSet());
            builder.Entity<City>().HasKey(city => city.Id);
            builder.Entity<City>().Property(city => city.Name).IsRequired();
            builder.Entity<Property>().HasKey(property => property.Id);
            builder.Entity<Property>().HasOne(property => property.City).WithMany()
                .HasForeignKey(property => property.CityId);
            var metadata = new ModelMetadata(builder.FinalizeModel().FindEntityType(typeof(Property)), typeof(CityBreaksContext));
            var modelType = new ModelType { Name = modelName, FullName = "Example." + modelName, Namespace = "Example" };
            object model = isController
                ? new ControllerWithContextTemplateModel(modelType, "Example.CityBreaksContext")
                {
                    ControllerName = "PropertiesController",
                    ControllerNamespace = "Example.Controllers",
                    ModelMetadata = metadata
                }
                : new RazorPageWithContextTemplateModel(modelType, "Example.CityBreaksContext")
                {
                    NamespaceName = "Example.Pages",
                    PageModelClassName = "IndexModel",
                    ViewDataTypeShortName = modelName,
                    ModelMetadata = metadata
                };

            var context = new CommonProjectContext
            {
                CompilationAssemblies = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                    .Split(Path.PathSeparator)
                    .Select(reference => new ResolvedReference(Path.GetFileNameWithoutExtension(reference), reference))
            };
            var compilation = new RoslynCompilationService(
                new ApplicationInfo("TestApp", repository.FullName), new DefaultAssemblyLoadContext(), context);
            var result = await new RazorTemplating(compilation).RunTemplateAsync(File.ReadAllText(path), model);

            Assert.Null(result.ProcessingException);
            var parameter = modelName == "Class" ? "c" : "p";
            var include = $".Include({parameter} => {parameter}.City)";
            Assert.Equal(isController ? 3 : 1, result.GeneratedText.Split(new[] { include }, StringSplitOptions.None).Length - 1);
            var generatedTree = CSharpSyntaxTree.ParseText(result.GeneratedText);
            var errors = generatedTree.GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            Assert.Empty(errors);

            if (modelName == "Property" && templateRoot == "legacy" &&
                (isController || templateName == Path.Combine("Bootstrap5", "ListPageModel.cshtml")))
            {
                var modelTree = CSharpSyntaxTree.ParseText("""
                    namespace Example
                    {
                        public class Property
                        {
                            public int Id { get; set; }
                            public int CityId { get; set; }
                            public City City { get; set; }
                        }
                        public class City
                        {
                            public int Id { get; set; }
                            public string Name { get; set; }
                        }
                        public class CityBreaksContext : Microsoft.EntityFrameworkCore.DbContext
                        {
                            public Microsoft.EntityFrameworkCore.DbSet<Property> Properties { get; set; }
                            public Microsoft.EntityFrameworkCore.DbSet<City> Cities { get; set; }
                        }
                    }
                    """);
                var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                    .Split(Path.PathSeparator)
                    .Select(reference => MetadataReference.CreateFromFile(reference));
                var generatedCompilation = CSharpCompilation.Create("Generated",
                    new[] { generatedTree, modelTree }, references,
                    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
                Assert.Empty(generatedCompilation.GetDiagnostics()
                    .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error));
            }
        }

        private class Property
        {
            public int Id { get; set; }
            public int CityId { get; set; }
            public City City { get; set; }
        }

        private class City
        {
            public int Id { get; set; }
            public string Name { get; set; }
        }

        private class CityBreaksContext : DbContext
        {
            public DbSet<Property> Properties { get; set; }
            public DbSet<City> Cities { get; set; }
        }
    }
}
