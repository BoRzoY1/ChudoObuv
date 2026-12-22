using Npgsql;

namespace ChudoObuv.Services;

public record Order(int Id, DateTime Date, string Client, string Version)
{
    public override string ToString() => $"№ {Id} · {Date:d} · {Client}";
}
public record Part(int Id, string Name, string Maker, decimal Size, int Qty, decimal Price)
{
    public override string ToString() => $"{Name} · {Maker} · р. {Size:0.#} · {Qty} × {Price:N2} ₽";
}

public class OrderStore(string password, Customer actor)
{
    private NpgsqlConnection Open()
    {
        var db = Database.CreateConnection(password);
        try
        {
            db.Open();
            using var cmd = Command(db, "SELECT role FROM public.users WHERE user_id=$1", actor.Id);
            if (cmd.ExecuteScalar() is not string role || role != actor.Role ||
                role is not ("Менеджер" or "Администратор"))
                throw new InvalidOperationException("Проверьте права и войдите заново.");
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    private static NpgsqlCommand Command(NpgsqlConnection db, string sql, params object[] args)
    {
        var cmd = new NpgsqlCommand(sql, db);
        foreach (var value in args)
            cmd.Parameters.AddWithValue(value);
        return cmd;
    }

    private List<T> Read<T>(string sql, Func<NpgsqlDataReader, T> row, params object[] args)
    {
        using var db = Open();
        using var cmd = Command(db, sql, args);
        using var reader = cmd.ExecuteReader();
        var result = new List<T>();
        while (reader.Read())
            result.Add(row(reader));
        return result;
    }

    private static int One(NpgsqlConnection db, string sql, params object[] args)
    {
        using var cmd = Command(db, sql, args);
        return cmd.ExecuteScalar() is int id ? id : throw new InvalidOperationException("Данные изменились. Обновите список.");
    }

    public List<Customer> Users() => Read("""
        SELECT user_id, concat_ws(' ', last_name, first_name, middle_name), role
        FROM public.users ORDER BY last_name, first_name, user_id
        """, r => new Customer(r.GetInt32(0), r.GetString(1), r.GetString(2)));

    public List<Order> Orders() => Read("""
        SELECT order_id, order_date, concat_ws(' ',last_name,first_name,middle_name), o.xmin::text
        FROM public.orders o JOIN public.users USING(user_id) ORDER BY order_id DESC
        """, r => new Order(r.GetInt32(0), r.GetDateTime(1), r.GetString(2), r.GetString(3)));

    public List<Part> Parts(int id) => Read("""
        SELECT order_item_id, product_name, manufacturer, size_value, quantity, i.price
        FROM public.order_items i JOIN public.stock_items USING(stock_item_id)
        JOIN public.products USING(product_id) JOIN public.sizes USING(size_id)
        WHERE order_id=$1 ORDER BY order_item_id
        """, r => new Part(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetDecimal(3),
            r.GetInt32(4), r.GetDecimal(5)), id);

    public void Change(Order order, DateTime? date, int[] keep)
    {
        bool delete = date == null;
        if (!delete && actor.Role != "Администратор")
            throw new InvalidOperationException("Недостаточно прав. Проверьте роль.");
        if (!delete && keep.Length == 0)
            throw new InvalidOperationException("Оставьте одну позицию или удалите заказ целиком.");
        using var db = Open();
        using var tx = db.BeginTransaction();
        // Блокируем именно ту версию заказа, которую открыл сотрудник.
        One(db, "SELECT order_id FROM public.orders WHERE order_id=$1 AND xmin::text=$2 FOR UPDATE",
            order.Id, order.Version);
        if (!delete)
        {
            using var check = Command(db, """
                SELECT count(*)::int FROM public.order_items
                WHERE order_id=$1 AND order_item_id=ANY($2)
                """, order.Id, keep);
            if ((int)check.ExecuteScalar()! != keep.Length)
                throw new InvalidOperationException("Состав изменился. Откройте заказ заново.");
        }
        using var cmd = Command(db, """
            WITH removed AS (
                DELETE FROM public.order_items WHERE order_id=$1 AND NOT(order_item_id=ANY($2))
                RETURNING stock_item_id, quantity)
            UPDATE public.stock_items s SET quantity_available=quantity_available+t.qty
            FROM (SELECT stock_item_id, sum(quantity) qty FROM removed GROUP BY stock_item_id) t
            WHERE s.stock_item_id=t.stock_item_id
            """, order.Id, delete ? Array.Empty<int>() : keep);
        cmd.ExecuteNonQuery();
        if (delete)
            One(db, "DELETE FROM public.orders WHERE order_id=$1 RETURNING order_id", order.Id);
        else
            One(db, "UPDATE public.orders SET order_date=$2 WHERE order_id=$1 RETURNING order_id",
                order.Id, DateOnly.FromDateTime(date.GetValueOrDefault()));
        tx.Commit();
    }
}
