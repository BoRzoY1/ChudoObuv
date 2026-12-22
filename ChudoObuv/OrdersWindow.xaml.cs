using System.Windows;
using Npgsql;
using ChudoObuv.Services;

namespace ChudoObuv;

public partial class OrdersWindow : Window
{
    private readonly OrderStore store;
    private Order? current;
    private List<Part> parts = new();
    public Customer? Client { get; private set; }

    public OrdersWindow(Customer user, string password)
    {
        InitializeComponent();
        store = new OrderStore(password, user);
        Person.Text = $"{user.Name}\n{user.Role}";
        Clients.ItemsSource = store.Users();
        Editor.Visibility = user.Role == "Администратор" ? Visibility.Visible : Visibility.Collapsed;
        ShowList();
    }

    private void ShowList()
    {
        Title = "Чудо Обувь — Заказы";
        Details.Visibility = Visibility.Collapsed;
        Overview.Visibility = Visibility.Visible;
        Orders.ItemsSource = null;
        Orders.ItemsSource = store.Orders();
    }

    private void Create(object sender, RoutedEventArgs e)
    {
        if (Clients.SelectedItem is not Customer client) Error("Выберите клиента.");
        else
        {
            Client = client;
            DialogResult = true;
        }
    }

    private void View(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (Orders.SelectedItem is not Order order) return;
        Orders.SelectedIndex = -1;
        parts = store.Parts(order.Id);
        current = order;
        Draw();
        OrderDate.SelectedDate = order.Date;
        Title = $"Чудо Обувь — Заказ № {order.Id}";
        Overview.Visibility = Visibility.Collapsed;
        Details.Visibility = Visibility.Visible;
    });

    private void Draw()
    {
        ItemsList.ItemsSource = parts.ToList();
        Total.Text = $"{current} · Итого {parts.Sum(x => x.Price * x.Qty):N2} ₽";
    }

    private void Back(object sender, RoutedEventArgs e) => Run(ShowList);

    private void DropPart(object sender, RoutedEventArgs e)
    {
        if (ItemsList.SelectedItem is not Part part) Error("Выберите позицию.");
        else if (parts.Count == 1) Error("Последнюю позицию можно удалить только вместе с заказом.");
        else
        {
            parts.Remove(part);
            Draw();
        }
    }

    private void Commit(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (current == null) return;
        bool delete = sender == DeleteButton;
        if (!delete && OrderDate.SelectedDate == null) throw new InvalidOperationException("Выберите дату.");
        if (!Ask(delete ? "Удалить весь заказ и вернуть пары?" : "Сохранить дату и состав заказа?")) return;
        store.Change(current, delete ? null : OrderDate.SelectedDate, parts.Select(x => x.Id).ToArray());
        current = null;
        Info(delete ? "Заказ удалён." : "Заказ изменён.");
        ShowList();
    });

    private static void Error(string text) =>
        MessageBox.Show(text, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);

    private static void Run(Action action)
    {
        try { action(); }
        catch (PostgresException ex) { Error($"PostgreSQL {ex.SqlState} · {ex.MessageText}. Проверьте базу и поля."); }
        catch (NpgsqlException) { Error("Проверьте сервер, порт и пароль. Вернитесь в список и проверьте заказ."); }
        catch (Exception ex) { Error(ex.Message); }
    }

    private static bool Ask(string text) =>
        MessageBox.Show(text, "Предупреждение", MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private static void Info(string text) =>
        MessageBox.Show(text, "Информация", MessageBoxButton.OK, MessageBoxImage.Information);
}
