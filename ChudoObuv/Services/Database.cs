using ChudoObuv.Models;
using Npgsql;

namespace ChudoObuv.Services;

public static class Database
{
    internal static NpgsqlConnection CreateConnection(string password)
    {
        var settings = new NpgsqlConnectionStringBuilder
        {
            Host = Environment.GetEnvironmentVariable("CHUDO_DB_HOST") ?? "localhost",
            Port = int.TryParse(Environment.GetEnvironmentVariable("CHUDO_DB_PORT"), out var port) ? port : 5432,
            Database = Environment.GetEnvironmentVariable("CHUDO_DB_NAME") ?? "chudo_obuv",
            Username = Environment.GetEnvironmentVariable("CHUDO_DB_USER") ?? "postgres",
            Password = password,
            Timeout = 5
        };
        return new NpgsqlConnection(settings.ConnectionString);
    }

    public static async Task<List<Product>> LoadAsync(
        string password, DateOnly calculationDate)
    {
        var currentStart = new DateOnly(calculationDate.Year, calculationDate.Month, 1);
        var previousStart = currentStart.AddMonths(-1);
        const string sql = """
            SELECT p.product_id, p.product_name, p.manufacturer, p.category,
                   COALESCE(p.composition, ''), COALESCE(p.image_path, ''), p.price,
                   COALESCE((SELECT SUM(s.quantity_available)
                             FROM public.stock_items s
                             WHERE s.product_id = p.product_id), 0) AS pairs,
                   NOT EXISTS (
                       SELECT 1
                       FROM public.stock_items si
                       JOIN public.order_items i ON i.stock_item_id = si.stock_item_id
                       JOIN public.orders o ON o.order_id = i.order_id
                       WHERE si.product_id = p.product_id
                         AND o.order_date >= @previousStart
                         AND o.order_date < @currentStart
                   ) AS has_discount, COALESCE(p.description, '')
            FROM public.products p
            ORDER BY p.product_id
            """;

        var products = new List<Product>();
        await using var connection = CreateConnection(password);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("previousStart", previousStart);
        command.Parameters.AddWithValue("currentStart", currentStart);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var product = new Product(
                reader.GetInt32(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetString(4), reader.GetString(5),
                reader.GetDecimal(6), reader.GetInt64(7), reader.GetBoolean(8), reader.GetString(9));
            products.Add(product);
        }
        return products;
    }

    public static async Task<Customer?> LoginAsync(string password, string login)
    {
        const string sql = """
            SELECT user_id, concat_ws(' ', last_name, first_name, middle_name), role
            FROM public.users WHERE login = @login
            """;
        await using var db = CreateConnection(password);
        await db.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, db);
        cmd.Parameters.AddWithValue("login", login);
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? new Customer(r.GetInt32(0), r.GetString(1), r.GetString(2)) : null;
    }

    public static async Task<List<Variant>> SizesAsync(string password, int id)
    {
        using var db = CreateConnection(password);
        await db.OpenAsync();
        using var cmd = new NpgsqlCommand("""
            SELECT stock_item_id, size_value, quantity_available
            FROM public.stock_items JOIN public.sizes USING (size_id)
            WHERE product_id = @id ORDER BY size_value
            """, db);
        cmd.Parameters.AddWithValue("id", id);
        using var r = await cmd.ExecuteReaderAsync();
        var rows = new List<Variant>();
        while (await r.ReadAsync())
            rows.Add(new(r.GetInt32(0), r.GetDecimal(1), r.GetInt32(2)));
        return rows;
    }

    public static async Task<int> SaveAsync(string password, int user, List<Line> lines)
    {
        if (lines.Count == 0) throw new InvalidOperationException("Заказ пуст.");
        using var db = CreateConnection(password);
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        using var cmd = new NpgsqlCommand(
            "INSERT INTO public.orders(order_date,user_id) VALUES(CURRENT_DATE,@u) RETURNING order_id", db, tx);
        cmd.Parameters.AddWithValue("u", user);
        int id = (int)(await cmd.ExecuteScalarAsync())!;
        // Без Commit отменится весь заказ, даже если не хватило последней пары.
        foreach (var line in lines.OrderBy(x => x.Size.Id))
        {
            using var add = new NpgsqlCommand("""
                WITH taken AS (
                    UPDATE public.stock_items SET quantity_available = quantity_available - @n
                    WHERE stock_item_id = @s AND @n > 0 AND quantity_available >= @n
                    RETURNING stock_item_id)
                INSERT INTO public.order_items(order_id,stock_item_id,quantity,price)
                SELECT @id, stock_item_id, @n, @price FROM taken
                """, db, tx);
            add.Parameters.AddWithValue("id", id);
            add.Parameters.AddWithValue("s", line.Size.Id);
            add.Parameters.AddWithValue("n", line.Qty);
            add.Parameters.AddWithValue("price", line.Item.FinalPrice);
            if (await add.ExecuteNonQueryAsync() != 1)
                throw new InvalidOperationException($"Проверьте остаток размера {line.Size.Value} у «{line.Item.Name}».");
        }
        await tx.CommitAsync();
        return id;
    }
}

public record Customer(int Id, string Name, string Role);
public record Variant(int Id, decimal Value, int Left)
{
    public override string ToString() => $"{Value:0.#} · доступно {Left}";
}
public record Line(Product Item, Variant Size, int Qty)
{
    public override string ToString() =>
        $"{Item.Name} / р. {Size.Value:0.#} / {Qty} × {Item.FinalPrice:N2} ₽";
}
