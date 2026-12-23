using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;

namespace UniversalPatcher.App;

internal enum PropertyKind { Text, YesNo, Choice, Font, Fixed }

/// <summary>One property of an object. Changes stay here until <see cref="Write"/>.</summary>
internal sealed class PropertyRow : ObservableObject
{
    private readonly object target;
    private readonly PropertyInfo property;
    /// <summary>The type of the property, without the "or nothing" of a nullable one.</summary>
    private readonly Type type;
    private readonly bool canWrite;
    private readonly object? original;
    /// <summary>The value of the object, or what replaces it.</summary>
    private object? value;
    /// <summary>What the user entered instead. Null when that is the text of the value.</summary>
    private string? entered;

    private PropertyRow(object target, PropertyInfo property)
    {
        (this.target, this.property) = (target, property);
        type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        canWrite = property.CanWrite;
        try
        {
            value = original = property.GetValue(target);
        }
        catch (TargetInvocationException ex)
        {
            canWrite = false;
            value = original = "(cannot be read: " + ex.InnerException?.Message + ")";
        }
        Kind = !canWrite ? PropertyKind.Fixed
            : property.PropertyType == typeof(bool) ? PropertyKind.YesNo
            : property.PropertyType.IsEnum ? PropertyKind.Choice
            : type == typeof(SerializableFont) ? PropertyKind.Font
            : type == typeof(string) || HasConverter(type) ? PropertyKind.Text : PropertyKind.Fixed;
        TypeName = type == typeof(bool) ? "yes/no" : type.IsEnum ? "choice" : type == typeof(string) ? "text" : type == typeof(SerializableFont) ? "font"
            : IsWhole(type) ? "whole number" : IsNumber(type) ? "number" : type == typeof(System.Drawing.Point) ? "position" : type == typeof(System.Drawing.Size) ? "size"
            : typeof(IEnumerable).IsAssignableFrom(type) ? "list" : type.Name;
        // A value without a name of its own, such as two keys pressed together, is one more to choose from.
        Choices = type.IsEnum ? new(Enum.GetValues(type).Cast<object>().Select(Format).Append(Text).Distinct()) : [];
    }

    /// <summary>The properties of an object in their own order. Of two with the same name the first counts, as in the original.</summary>
    public static List<PropertyRow> Of(object target) => target.GetType().GetProperties().Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
        .DistinctBy(p => p.Name).Select(p => new PropertyRow(target, p)).ToList();

    public string Name => property.Name;
    public string TypeName { get; }
    public PropertyKind Kind { get; }
    public ObservableCollection<string> Choices { get; }
    public bool IsChanged => entered != null || !ReferenceEquals(value, original);
    /// <summary>Why the entered text cannot be used, or null.</summary>
    public string? Problem => ProblemWith(Text);
    public bool IsWrong => Problem != null;
    public SerializableFont? Font => (TryRead(Text, out object? font) ? font : value) as SerializableFont;

    public string Text
    {
        get => entered ?? Format(value);
        set
        {
            if (value == Text)
                return;
            entered = value == Format(this.value) ? null : value;
            OnPropertyChanged(string.Empty);    // Everything here depends on it.
        }
    }

    public bool IsYes
    {
        get => Text == bool.TrueString;
        set => Text = value.ToString();
    }

    public string? ProblemWith(string text) => TryRead(text, out _) ? null : $"{Name}: \"{text}\" cannot be used. It must be {Expected()}.";

    /// <summary>Takes a text from elsewhere, where names may be spelled differently, such as "true".</summary>
    public void Paste(string text) => Text = Kind is PropertyKind.YesNo or PropertyKind.Choice && TryRead(text, out object? read) ? Format(read) : text;

    /// <summary>Replaces the value by another one of the right type.</summary>
    public void Set(object? newValue)
    {
        (value, entered) = (newValue, null);
        if (Kind == PropertyKind.Choice && !Choices.Contains(Text))
            Choices.Add(Text);
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Takes the value which another object of the same type has.</summary>
    public void Reset(object defaults)
    {
        if (canWrite)
            Set(property.GetValue(defaults));
    }

    /// <summary>Gives the object the new value.</summary>
    /// <exception cref="TargetInvocationException">The object does not accept it.</exception>
    public void Write()
    {
        TryRead(Text, out object? result);
        property.SetValue(target, result);
    }

    public void Undo() => property.SetValue(target, original);

    /// <summary>Notes the change that <see cref="Write"/> made, so that the Tuner's list of changes can show and undo it.</summary>
    public void Remember(string collection, string item) =>
        Upatcher.AddToRedoLog(target, null, collection, item, Name, ReDo.RedoAction.Edit, original, property.GetValue(target));

    // ---------------------------------------------------------------- texts and values

    private static bool IsWhole(Type type) => Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.UInt64;
    private static bool IsNumber(Type type) => Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.Decimal;
    /// <summary>Points, sizes, colours and other types that come with a translation from and to text.</summary>
    private static bool HasConverter(Type type) => TypeDescriptor.GetConverter(type) is { } c && c.CanConvertFrom(typeof(string)) && c.CanConvertTo(typeof(string));

    private static string Format(object? value) => value switch
    {
        null => "",
        string text => text,
        bool or Enum or SerializableFont => value.ToString() ?? "",
        IEnumerable list => string.Join("; ", list.Cast<object?>()),
        _ when !IsNumber(value.GetType()) && HasConverter(value.GetType()) => TypeDescriptor.GetConverter(value).ConvertToInvariantString(value) ?? "",
        _ => Convert.ToString(value, CultureInfo.CurrentCulture) ?? ""
    };

    private bool TryRead(string text, out object? result)
    {
        result = value;
        if (text == Format(value))
            return true;
        try
        {
            result = Read(text);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private object? Read(string text)
    {
        if (type == typeof(string))
            return text;
        if (text == "" && property.PropertyType != type)
            return null;
        if (type == typeof(SerializableFont))
        {
            // Its constructor accepts anything, and then has no name or no size.
            string[] parts = text.Split(';');
            if (parts.Length != 3 || parts[0].Trim() == "" || !(float.Parse(parts[1], NumberStyles.Float) > 0))
                throw new FormatException();
            Enum.Parse<System.Drawing.FontStyle>(parts[2]);
            return new SerializableFont(text);
        }
        if (type.IsEnum)
            return Enum.Parse(type, Choices.FirstOrDefault(c => c.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase)) ?? throw new FormatException());
        // Without this, 0,5 is read as 5 where the comma separates thousands.
        if (type == typeof(double))
            return double.Parse(text, NumberStyles.Float);
        if (type == typeof(float))
            return float.Parse(text, NumberStyles.Float);
        if (type == typeof(decimal))
            return decimal.Parse(text, NumberStyles.Float);
        return IsNumber(type) ? Convert.ChangeType(text, type) : TypeDescriptor.GetConverter(type).ConvertFromInvariantString(text) ?? throw new FormatException();
    }

    private string Expected() =>
        IsWhole(type) ? $"a whole number from {type.GetField("MinValue")!.GetValue(null)} to {type.GetField("MaxValue")!.GetValue(null)}"
        : IsNumber(type) ? $"a number such as {0.5}"
        : type == typeof(bool) ? "True or False"
        : type.IsEnum ? "one of the names in the list"
        : type == typeof(SerializableFont) ? $"a name, a size and a style, such as Consolas;{8.5};Bold"
        : type == typeof(System.Drawing.Point) || type == typeof(System.Drawing.Size) ? "two whole numbers such as 800, 600"
        : "a value of the type " + type.Name;
}
