using System.Windows.Markup;

namespace AnWa.NetBoxPorter.Gui.Windows;

/// <summary>A text in the language of the application: <c>{w:Text 'Endpoints'}</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TextExtension(string english) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(english);
}
