using ChudoObuv.Models;
using System.Windows;
using ChudoObuv.Services;
using Npgsql;

namespace ChudoObuv;

public partial class MainWindow : Window
{
    private Customer? user;
    private Customer? buyer;
    private bool Staff => user?.Role is "Менеджер" or "Администратор";
    private List<Product> all = new();

    public MainWindow()
    {
        InitializeComponent();
        DbPassword.Focus();
    }

    private async void LoadClick(object sender, RoutedEventArgs e)
    {
        IsEnabled = false;
        StatusText.Text = "Загрузка…";
        Catalog.ItemsSource = null;
        try
        {
            var date = DateOnly.FromDateTime(DateTime.Today);
            all = await Database.LoadAsync(DbPassword.Password, date);
            var category = Category.SelectedItem ?? "";
            Category.ItemsSource = all.Select(p => p.Category).Distinct().Order().Prepend("Все категории");
            Category.SelectedIndex = Math.Max(0, Category.Items.IndexOf(category));
            if (Sort.SelectedIndex < 0) Sort.SelectedIndex = 0;
            Filter(sender, e);
            DbLabel.Visibility = DbPassword.Visibility = LoadButton.Visibility = Visibility.Collapsed;
            Session.Visibility = Person.Visibility = Visibility.Visible;
        }
        catch (PostgresException error)
        {
            StatusText.Text = $"PostgreSQL {error.SqlState}: {error.MessageText}";
        }
        catch (NpgsqlException)
        {
            StatusText.Text = "Проверьте сервер, порт и параметры подключения.";
        }
        catch (Exception error)
        {
            StatusText.Text = $"Не удалось открыть каталог: {error.Message}";
        }
        finally
        {
            IsEnabled = true;
        }
    }

    private static void Error(string text) =>
        MessageBox.Show(text, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);

    private async void SignIn(object sender, RoutedEventArgs e)
    {
        if (user == null)
        {
            string login = Login.Text.Trim();
            if (login == "") { Error("Введите логин."); return; }
            IsEnabled = false;
            try { user = await Database.LoginAsync(DbPassword.Password, login); }
            catch (Exception) { Error("Не удалось войти. Проверьте подключение к БД."); return; }
            finally { IsEnabled = true; }
            if (user == null) { Error("Логин не найден. Проверьте написание."); return; }
        }
        else
        {
            if ((lines.Count > 0 || buyer != null) && !Agree("Выйти и очистить заказ?")) return;
            lines.Clear();
            buyer = null;
            user = null;
            Login.Clear();
            Query.Clear();
            Category.SelectedIndex = Sort.SelectedIndex = 0;
        }
        Login.IsEnabled = user == null;
        EnterButton.Content = user == null ? "Войти" : "Выйти";
        Person.Text = user == null ? "Гость" : $"{user.Name}\n{user.Role}";
        Filter(sender, e);
    }

    private void Filter(object sender, RoutedEventArgs e)
    {
        ShowCatalog();
        var products = all;
        if (user != null)
        {
            var q = Query.Text.Trim();
            products = all.Where(p => Category.SelectedIndex <= 0 || p.Category == (string)Category.SelectedItem)
                .Where(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                         || p.Description.Contains(q, StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => Sort.SelectedIndex == 1 ? -p.FinalPrice : p.FinalPrice).ToList();
        }
        var date = DateOnly.FromDateTime(DateTime.Today);
        Catalog.ItemsSource = products.Select(product => new
        {
            Item = product,
            Photo = ProductImage.Load(product.ImageName)
        }).ToList();

        var pairs = products.Sum(product => product.Pairs);
        var discounts = products.Count(product => product.HasDiscount);
        StatusText.Text = $"На {date:dd.MM.yyyy}  ·  Моделей: {products.Count} из {all.Count}  ·  Пар: {pairs}  ·  Со скидкой: {discounts}";
        if (products.Count == 0) StatusText.Text = "Нет моделей. Очистите поиск или смените категорию.";
    }

    private Product? current;
    private readonly List<Line> lines = new();

    private static bool Agree(string text) =>
        MessageBox.Show(text, "Предупреждение", MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void ShowCatalog()
    {
        OrdersButton.Visibility = Staff ? Visibility.Visible : Visibility.Collapsed;
        ForClient.Text = buyer == null ? "" : $"Клиент · {buyer.Name}";
        Title = "Чудо Обувь — Каталог моделей";
        Catalog.Visibility = Visibility.Visible;
        Details.Visibility = Visibility.Collapsed;
        Tools.Visibility = user == null ? Visibility.Collapsed : Visibility.Visible;
        Cart.Visibility = lines.Count == 0 && buyer == null ? Visibility.Collapsed : Visibility.Visible;
        Basket.ItemsSource = lines.ToList();
        Total.Text = $"Заказ · {lines.Count} поз. · {lines.Sum(x => x.Item.FinalPrice * x.Qty):N2} ₽";
    }

    private void Back(object sender, RoutedEventArgs e) => ShowCatalog();

    private async void OpenItem(object sender, RoutedEventArgs e)
    {
        if (Catalog.SelectedValue is not Product p) return;
        Catalog.SelectedIndex = -1;
        if (user != null) await OpenAsync(p.Id);
    }

    private async void Edit(object sender, RoutedEventArgs e)
    {
        if (Basket.SelectedItem is Line line) await OpenAsync(line.Item.Id, line.Size.Id);
        else Error("Выберите позицию.");
    }

    private async Task OpenAsync(int id, int? stock = null)
    {
        IsEnabled = false;
        try
        {
            var pass = DbPassword.Password;
            var fresh = await Database.LoadAsync(pass, DateOnly.FromDateTime(DateTime.Today));
            current = fresh.FirstOrDefault(p => p.Id == id);
            if (current == null) { Error("Обновите каталог."); return; }
            var rows = await Database.SizesAsync(pass, id);
            Details.DataContext = new { Item = current, Photo = ProductImage.Load(current.ImageName) };
            RangeText.Text = "Размеры — " + string.Join(", ", rows.Select(x => x.Value.ToString("0.#")));
            Sizes.ItemsSource = rows.Where(x => x.Left > 0).ToList();
            Sizes.SelectedItem = rows.Find(x => x.Id == stock && x.Left > 0);
            Sizes.IsEnabled = stock == null;
            if (stock != null && Sizes.SelectedItem == null)
            { ShowCatalog(); Error("Размер закончился. Удалите позицию."); return; }
            if (Sizes.Items.Count == 0) RangeText.Text += " · Нет в наличии";
            if (stock == null) Qty.Text = "1";
            Title = "Чудо Обувь — " + current.Name;
            Tools.Visibility = Catalog.Visibility = Visibility.Collapsed;
            Details.Visibility = Visibility.Visible;
        }
        catch (Exception) { ShowCatalog(); Error("Не удалось открыть товар. Проверьте подключение."); }
        finally { IsEnabled = true; }
    }

    private void Pick(object sender, RoutedEventArgs e)
    {
        if (Sizes.SelectedItem is Variant size)
            Qty.Text = (lines.Find(x => x.Size.Id == size.Id)?.Qty ?? 1).ToString();
    }

    private void Put(object sender, RoutedEventArgs e)
    {
        if (current == null || Sizes.SelectedItem is not Variant size)
        { Error("Выберите размер."); return; }
        if (!int.TryParse(Qty.Text, out int n) || n < 1 || n > size.Left)
        { Error($"Введите целое число пар от 1 до {size.Left}."); return; }
        // Повторный выбор размера заменяет количество.
        lines.RemoveAll(x => x.Size.Id == size.Id);
        lines.Add(new(current, size, n));
        ShowCatalog();
    }

    private void Remove(object sender, RoutedEventArgs e)
    {
        if (Basket.SelectedItem is not Line line) { Error("Выберите позицию."); return; }
        if (Agree("Удалить позицию?")) { lines.Remove(line); ShowCatalog(); }
    }

    private void Cancel(object sender, RoutedEventArgs e)
    {
        if (Agree("Очистить заказ без сохранения?")) { lines.Clear(); buyer = null; ShowCatalog(); }
    }

    private void OpenOrders(object sender, RoutedEventArgs e)
    {
        if (!Staff || user == null) return;
        if (lines.Count > 0 || buyer != null)
        { Error("Завершите текущий заказ или нажмите «Отказаться»."); return; }
        try
        {
            var window = new OrdersWindow(user, DbPassword.Password) { Owner = this };
            if (window.ShowDialog() == true)
            {
                buyer = window.Client;
                Query.Clear();
                Category.SelectedIndex = 0;
            }
            ShowCatalog();
            LoadClick(sender, e);
        }
        catch (Exception ex) { Error($"Не удалось открыть заказы. {ex.Message}"); }
    }

    private async void Confirm(object sender, RoutedEventArgs e)
    {
        if (user == null) return;
        if (lines.Count == 0) { Error("Добавьте товар в заказ."); return; }
        var client = buyer ?? user;
        if (!Agree($"{Total.Text}\nКлиент · {client.Name}\nСохранить заказ?")) return;
        IsEnabled = false;
        int id;
        try { id = await Database.SaveAsync(DbPassword.Password, client.Id, lines); }
        catch (InvalidOperationException ex) { Error(ex.Message); return; }
        catch (Exception) { Error("Перед повтором проверьте заказ в БД."); return; }
        finally { IsEnabled = true; }
        lines.Clear();
        buyer = null;
        ShowCatalog();
        MessageBox.Show($"Заказ № {id} сохранён.", "Информация", MessageBoxButton.OK, MessageBoxImage.Information);
        if (Staff) OpenOrders(sender, e);
        else LoadClick(sender, e);
    }
}
