using System.Windows.Data;

namespace Bloxstrap.UI.Converters
{
    /// <summary>
    /// Whether the bound value equals the converter parameter. Handy for lighting up the one item that is selected.
    /// </summary>
    internal class EqualsConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => Equals(value, parameter);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
