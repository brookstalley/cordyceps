using System;
using Cordyceps.Core;
using Xunit;

// Grasshopper's own namespace and type name, because the component is recognised by them.
namespace MathComponents.ExpressionComponents
{
    /// <summary>The members of Grasshopper's Expression component that Cordyceps uses.</summary>
    public class Component_Expression
    {
        public string Expression { get; set; } = "Format(\"{0}, {1}\", x, y)";
    }
}

// The obsolete component carries the same property under another name.
namespace MathComponents.ExpressionComponentsObsolete
{
    public class Component_Expression_N_OBSOLETE
    {
        public string Expression { get; set; }
    }
}

namespace Cordyceps.Tests
{
    /// <summary>Unit tests for <see cref="ExpressionComponent"/>, against a stand-in for Grasshopper's type.</summary>
    public class ExpressionComponentTests
    {
        private sealed class NoFormula { }

        [Fact]
        public void Is_ByFullTypeNameOnly()
        {
            Assert.True(ExpressionComponent.Is(new MathComponents.ExpressionComponents.Component_Expression()));
            Assert.False(ExpressionComponent.Is(new MathComponents.ExpressionComponentsObsolete.Component_Expression_N_OBSOLETE()));
            Assert.False(ExpressionComponent.Is("x*2"));
            Assert.False(ExpressionComponent.Is(null));
        }

        [Theory]
        [InlineData("-x*2")]
        [InlineData("")]
        public void Write_ThenRead_ReturnsTheFormula(string formula)
        {
            var component = new MathComponents.ExpressionComponents.Component_Expression();

            ExpressionComponent.Write(component, formula);

            Assert.Equal(formula, component.Expression);
            Assert.Equal(formula, ExpressionComponent.Read(component));
        }

        [Fact]
        public void Read_OfNoFormula_IsEmpty()
        {
            Assert.Equal("", ExpressionComponent.Read(new MathComponents.ExpressionComponents.Component_Expression { Expression = null }));
        }

        [Fact]
        public void AComponentWithoutTheProperty_IsAnError_NotAnEmptyFormula()
        {
            var error = Assert.Throws<InvalidOperationException>(() => ExpressionComponent.Read(new NoFormula()));

            Assert.Contains("'Expression'", error.Message);
            Assert.Throws<InvalidOperationException>(() => ExpressionComponent.Write(new NoFormula(), "x"));
        }
    }
}
