using static FixFinder.Core.Checking.Guides.LogicGuides;

namespace FixFinder.Core.Checking.Guides;

/// <summary>
/// Guides for what SQL runs without a word and its writer did not mean, each explained for someone new to programming. What each says was seen
/// in SQLite 3.53 and in PostgreSQL 19, and the tests run every example in SQLite.
/// </summary>
internal static class SqlPatternGuides
{
    private const string NoError = "The statement runs and no error is given, so only the rows show it.";

    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        // ---- A value that is missing ----

        GuideFor(["logic-sql-equals-null"], "A missing value asked for with =",
            "NULL stands for a value that is not known. Whether an unknown value is equal to another is not known either, so = NULL and <> NULL give NULL, which WHERE does not take for true. IS NULL and IS NOT NULL ask whether there is a value at all.",
            $"No row passes, those with no value among them. {NoError}",
            "Write IS NULL for the rows with no value, and IS NOT NULL for those with one.",
            """
            CREATE TABLE customers (name TEXT, city TEXT);
            INSERT INTO customers (name, city) VALUES ('Ada', 'London'), ('Grace', NULL);
            SELECT name FROM customers WHERE city IS NULL;
            """),

        GuideFor(["logic-sql-case-when-null"], "WHEN NULL, which is never chosen",
            "CASE with a value after it compares that value with each WHEN as = does, and nothing is equal to NULL. So the branch for a missing value is never taken, and the ELSE is.",
            $"A missing value gets the answer of the ELSE, or NULL where there is none. {NoError}",
            "Write a whole condition after each WHEN, with IS NULL for the missing value, and no value after CASE.",
            """
            CREATE TABLE customers (name TEXT, city TEXT);
            INSERT INTO customers (name, city) VALUES ('Ada', 'London'), ('Grace', NULL);
            SELECT name, CASE WHEN city IS NULL THEN 'nowhere' ELSE city END FROM customers;
            """),

        GuideFor(["logic-sql-not-in-null"], "NOT IN a list with a missing value",
            "NOT IN is true where the value differs from every one in the list. With a NULL among them, whether it differs from that one is not known, so NOT IN is never true. IN has no such trouble: one equal value is enough for it.",
            $"The query finds nothing at all, however many rows there are to find. {NoError}",
            "Leave the missing values out of the query in brackets with IS NOT NULL, or use NOT EXISTS.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER);
            INSERT INTO customers (id, name) VALUES (1, 'Ada'), (2, 'Grace');
            INSERT INTO orders (id, customer_id) VALUES (7, 1), (8, NULL);
            SELECT name FROM customers WHERE id NOT IN (SELECT customer_id FROM orders WHERE customer_id IS NOT NULL);
            """),

        GuideFor(["logic-sql-missing-in-a-sum"], "A sum with a value that can be missing",
            "Anything added to, taken from or joined with NULL gives NULL: with one part unknown, so is the whole. COALESCE gives the first of its values that is not NULL, so COALESCE(discount, 0) is 0 where there is no discount.",
            $"The whole answer is empty for such a row, and not only the part that is missing. {NoError}",
            "Say with COALESCE what to use where there is no value: 0 in a sum, and '' in a text.",
            """
            CREATE TABLE orders (id INTEGER PRIMARY KEY, total INTEGER, discount INTEGER);
            INSERT INTO orders (id, total, discount) VALUES (1, 30, 5), (2, 45, NULL);
            SELECT id, total - COALESCE(discount, 0) FROM orders;
            """),

        // ---- Joins ----

        GuideFor(["logic-sql-join-without-condition"], "Two tables with nothing to join them",
            "Two tables in FROM give every pair of their rows, unless a condition says which belong together. 3 customers and 4 orders make 12 pairs, most of them of a customer and somebody else's order.",
            $"Each row comes back many times, beside rows it has nothing to do with, and sums over them are many times too large. {NoError}",
            "Write JOIN and ON, with the column of one table that says which row of the other it belongs to.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER, total INTEGER);
            INSERT INTO customers (id, name) VALUES (1, 'Ada'), (2, 'Alan');
            INSERT INTO orders (id, customer_id, total) VALUES (7, 1, 30), (8, 2, 15);
            SELECT name, total FROM customers JOIN orders ON orders.customer_id = customers.id;
            """),

        GuideFor(["logic-sql-join-on-wrong-column"], "Two tables joined by columns that do not belong together",
            "Each table numbers its own rows, so order 2 and customer 2 have nothing to do with each other. Whose an order is stands in the column that refers to the other table.",
            $"Rows are put beside others that only happen to have the same number, and the answer looks right. {NoError}",
            "Join by the column that refers to the other table, with that table's own key on the other side of the =.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER REFERENCES customers (id), total INTEGER);
            INSERT INTO customers (id, name) VALUES (1, 'Ada'), (2, 'Alan');
            INSERT INTO orders (id, customer_id, total) VALUES (1, 2, 30), (2, 1, 15);
            SELECT name, total FROM customers JOIN orders ON orders.customer_id = customers.id;
            """),

        GuideFor(["logic-sql-natural-join"], "NATURAL JOIN by a column that only has the same name",
            "NATURAL JOIN takes every column both tables have by that name and asks for the same value in them. Two tables that each number their rows in a column named id are joined by that number, which says nothing of what belongs together.",
            $"Rows are put beside others that only happen to have the same number. And a column added later to both tables changes the answer. {NoError}",
            "Write JOIN and say with ON which columns belong together.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER REFERENCES customers (id), total INTEGER);
            INSERT INTO customers (id, name) VALUES (1, 'Ada'), (2, 'Alan');
            INSERT INTO orders (id, customer_id, total) VALUES (1, 2, 30), (2, 1, 15);
            SELECT name, total FROM customers JOIN orders ON orders.customer_id = customers.id;
            """),

        GuideFor(["logic-sql-left-join-undone"], "A LEFT JOIN whose extra rows are dropped again",
            "LEFT JOIN keeps a row of the first table that has none in the second, with NULL in the second one's columns. A condition in WHERE on one of those columns is not true of NULL, so it drops just the rows LEFT JOIN was written to keep. A condition in ON " +
            "only says which rows belong together, and drops none of the first table.",
            $"The answer is that of a plain JOIN: what has nothing in the other table is left out. {NoError}",
            "Move the condition from WHERE into ON, after AND. If only rows with a match are wanted, write JOIN.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER, total INTEGER);
            INSERT INTO customers (id, name) VALUES (1, 'Ada'), (2, 'Alan');
            INSERT INTO orders (id, customer_id, total) VALUES (7, 1, 30);
            SELECT name, total FROM customers LEFT JOIN orders ON orders.customer_id = customers.id AND total > 25;
            """),

        GuideFor(["logic-sql-count-star-left-join"], "COUNT(*) after a LEFT JOIN, which counts none as one",
            "LEFT JOIN gives a row even where there is nothing to join, with NULL in the other table's columns, and COUNT(*) counts rows, that one too. COUNT of a column counts only the rows that have a value there.",
            $"What has none is shown with 1. {NoError}",
            "Count a column of the joined table that always has a value, such as its key.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER);
            INSERT INTO customers (id, name) VALUES (1, 'Ada'), (2, 'Alan');
            INSERT INTO orders (id, customer_id) VALUES (7, 1);
            SELECT name, COUNT(orders.id) FROM customers LEFT JOIN orders ON orders.customer_id = customers.id GROUP BY customers.id, name;
            """),

        GuideFor(["logic-sql-counted-many-times"], "Rows counted once for each row of another table",
            "Joined to two tables at once, a customer with 2 orders and 3 payments gives 6 rows: every order beside every payment. COUNT counts those rows, so it shows 6 of each.",
            $"The counts are multiplied with one another. They are right only where one of the two is 1 or none. {NoError}",
            "Count each row once, with COUNT(DISTINCT ...) of its key, or count each table in a query of its own.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER);
            CREATE TABLE payments (id INTEGER PRIMARY KEY, customer_id INTEGER);
            INSERT INTO customers (id, name) VALUES (1, 'Ada');
            INSERT INTO orders (id, customer_id) VALUES (7, 1), (8, 1);
            INSERT INTO payments (id, customer_id) VALUES (1, 1), (2, 1), (3, 1);
            SELECT name, COUNT(DISTINCT orders.id), COUNT(DISTINCT payments.id)
            FROM customers LEFT JOIN orders ON orders.customer_id = customers.id LEFT JOIN payments ON payments.customer_id = customers.id
            GROUP BY customers.id, name;
            """),

        GuideFor(["logic-sql-added-many-times"], "A value added once for each row of another table",
            "A join gives a customer's row again for each of their orders. SUM of a column of the customer adds it each of those times.",
            $"The sum is too large by as many times as there are rows joined. {NoError}",
            "Add the column up in a query of its own, over its own table alone.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT, credit INTEGER);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER);
            INSERT INTO customers (id, name, credit) VALUES (1, 'Ada', 50), (2, 'Alan', 20);
            INSERT INTO orders (id, customer_id) VALUES (7, 1), (8, 1);
            SELECT SUM(credit) FROM customers WHERE id IN (SELECT customer_id FROM orders);
            """),

        // ---- Conditions ----

        GuideFor(["logic-sql-nothing-passes"], "Conditions no row can pass",
            "WHERE asks about one row at a time, and a column holds one value in a row. AND asks for both conditions of that one value, and no value passes the two.",
            $"The query finds nothing, whatever the table holds. {NoError}",
            "Write OR where either one is enough, or IN with the values that are wanted.",
            """
            CREATE TABLE customers (name TEXT, city TEXT);
            INSERT INTO customers (name, city) VALUES ('Ada', 'London'), ('Alan', 'Leeds'), ('Grace', 'York');
            SELECT name FROM customers WHERE city IN ('London', 'Leeds');
            """),

        GuideFor(["logic-sql-everything-passes"], "Conditions every row passes",
            "OR asks for one of its conditions, and every value passes one or the other: what is equal to the first text differs from the second.",
            $"Nothing is left out, those that were meant to be among them. {NoError}",
            "Write AND, as both have to hold for a row that is wanted, or NOT IN with the values that are not.",
            """
            CREATE TABLE customers (name TEXT);
            INSERT INTO customers (name) VALUES ('Ada'), ('Alan'), ('Grace');
            SELECT name FROM customers WHERE name <> 'Ada' AND name <> 'Alan';
            """),

        GuideFor(["logic-sql-between-backwards"], "BETWEEN with its ends the wrong way round",
            "BETWEEN 20 AND 100 asks for values of 20 or more that are 100 or less. With the higher end first, a value would have to be 100 or more and 20 or less at once.",
            $"The query finds nothing. {NoError}",
            "Write the lower end first.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER);
            INSERT INTO marks (name, mark) VALUES ('Ada', 90), ('Alan', 15);
            SELECT name FROM marks WHERE mark BETWEEN 20 AND 100;
            """),

        GuideFor(["logic-sql-value-alone"], "A value after OR that is compared with nothing",
            "Each side of OR is a condition of its own, so city = 'London' OR 'Leeds' does not ask whether city is one of the two. 'Leeds' alone is no comparison: SQLite takes a text that starts with no number for false, and a number other than 0 for true.",
            $"The value adds no rows to the answer, or lets every row in. {NoError}",
            "Write the whole comparison on both sides of OR, or IN with all the values.",
            """
            CREATE TABLE customers (name TEXT, city TEXT);
            INSERT INTO customers (name, city) VALUES ('Ada', 'London'), ('Alan', 'Leeds'), ('Grace', 'York');
            SELECT name FROM customers WHERE city IN ('London', 'Leeds');
            """),

        GuideFor(["logic-sql-and-before-or"], "AND and OR with no brackets",
            "AND is settled before OR, as * is before +. So a OR b AND c asks for a, or for both b and c, and c is not asked of the rows that pass a.",
            $"Rows that pass the first condition come back even where the last one does not hold. {NoError}",
            "Put brackets round the part that belongs together.",
            """
            CREATE TABLE customers (name TEXT, city TEXT, credit INTEGER);
            INSERT INTO customers (name, city, credit) VALUES ('Ada', 'London', 20), ('Alan', 'Leeds', 90);
            SELECT name FROM customers WHERE (city = 'London' OR city = 'Leeds') AND credit > 50;
            """),

        GuideFor(["logic-sql-compared-with-itself"], "A column compared with itself",
            "A name inside a query in brackets is that query's own column where it has one of that name. So customer_id = customer_id there means the same column on both sides, and not the one of the query around it.",
            $"The condition holds for every row with a value, so it picks nothing out. {NoError}",
            "Write before each column the name its table goes by, so that the two sides differ.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER);
            INSERT INTO customers (id, name) VALUES (1, 'Ada'), (2, 'Alan');
            INSERT INTO orders (id, customer_id) VALUES (7, 1);
            SELECT name FROM customers WHERE EXISTS (SELECT 1 FROM orders WHERE orders.customer_id = customers.id);
            """),

        GuideFor(["logic-sql-column-from-outside"], "A column the query in brackets takes from the one around it",
            "A query in brackets may use the columns of the query around it. So a name its own table does not have is no error there: it is the outer row's own value, which is then looked for among copies of itself.",
            $"Every row passes, as long as the query in brackets finds anything at all. {NoError}",
            "Ask in the brackets for a column of the table that is read there, and write the table's name before it, so that a wrong one is refused.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT, city TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER);
            INSERT INTO customers (id, name, city) VALUES (1, 'Ada', 'London'), (2, 'Alan', 'Leeds');
            INSERT INTO orders (id, customer_id) VALUES (7, 1), (8, 2);
            SELECT id FROM orders WHERE customer_id IN (SELECT customers.id FROM customers WHERE city = 'Leeds');
            """),

        GuideFor(["logic-sql-exists-count"], "EXISTS asked of a count",
            "EXISTS is true where the query in brackets gives a row, whatever is in it. COUNT, SUM and the like with no GROUP BY always give one, which holds 0 or NULL where nothing was found.",
            $"EXISTS is always true, so every row passes. {NoError}",
            "Ask for the rows themselves, as in SELECT 1.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER);
            INSERT INTO customers (id, name) VALUES (1, 'Ada'), (2, 'Alan');
            INSERT INTO orders (id, customer_id) VALUES (7, 1);
            SELECT name FROM customers WHERE EXISTS (SELECT 1 FROM orders WHERE orders.customer_id = customers.id);
            """),

        GuideFor(["logic-sql-one-of-many-rows"], "One value compared with a query that gives many",
            "= compares one value with one value. Where the query in brackets gives several rows, SQLite takes the first and leaves the others, and PostgreSQL stops with an error.",
            "In SQLite the rows that belong to the others are missing from the answer, with no error. In PostgreSQL the query fails as soon as there is a second row.",
            "Write IN for =, which compares with all of them. If one row is meant, say which, with a condition that only one passes.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER, total INTEGER);
            INSERT INTO customers (id, name) VALUES (1, 'Ada'), (2, 'Alan');
            INSERT INTO orders (id, customer_id, total) VALUES (7, 1, 30), (8, 2, 45);
            SELECT name FROM customers WHERE id IN (SELECT customer_id FROM orders WHERE total > 15);
            """),

        GuideFor(["logic-sql-case-never-reached"], "A branch of CASE that is never reached",
            "CASE takes the first WHEN that is true and looks at no other. A condition that asks for less, higher up, has already taken every value this one asks for.",
            $"The branch below is never chosen, and its rows get the answer of the one above. {NoError}",
            "Ask for the narrowest condition first: for the highest limit, where they ask for more than a limit.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER);
            INSERT INTO marks (name, mark) VALUES ('Ada', 90), ('Alan', 60), ('Grace', 30);
            SELECT name, CASE WHEN mark >= 80 THEN 'merit' WHEN mark >= 50 THEN 'pass' ELSE 'fail' END FROM marks;
            """),

        // ---- Texts and patterns ----

        GuideFor(["logic-sql-pattern-sign"], "A LIKE pattern with another sign than SQL's",
            "In LIKE, % stands for any number of letters and _ for one letter. * and ?, which files are searched with, are ordinary characters there.",
            $"Only a text with a * in it is found. {NoError}",
            "Write % for any letters, and _ for one.",
            """
            CREATE TABLE customers (name TEXT);
            INSERT INTO customers (name) VALUES ('Ada'), ('Alan'), ('Grace');
            SELECT name FROM customers WHERE name LIKE 'A%';
            """),

        GuideFor(["logic-sql-pattern-with-equals"], "A pattern compared with =",
            "% stands for any letters only after LIKE. With = it is a % and nothing else, so the text would have to hold one.",
            $"Nothing is found. {NoError}",
            "Write LIKE for =, or take the % out if the whole text is meant.",
            """
            CREATE TABLE customers (name TEXT);
            INSERT INTO customers (name) VALUES ('Ada'), ('Alan'), ('Grace');
            SELECT name FROM customers WHERE name LIKE 'A%';
            """),

        GuideFor(["logic-sql-text-in-double-quotes"], "A text in double quotes",
            "Single quotes are for texts and double quotes for names: \"order\" is a table or a column of that name. Where nothing has the name, SQLite takes it for a text after all, and PostgreSQL stops with an error.",
            "It works in SQLite until a column of that name is there, and is then compared with that column. In PostgreSQL it does not run.",
            "Write texts in single quotes.",
            """
            CREATE TABLE customers (name TEXT, city TEXT);
            INSERT INTO customers (name, city) VALUES ('Ada', 'London'), ('Alan', 'Leeds');
            SELECT name FROM customers WHERE city = 'Leeds';
            """),

        GuideFor(["logic-sql-texts-added"], "Texts joined with +",
            "+ adds numbers. SQLite takes each text for the number it starts with, or 0, so adding two names gives 0. || joins texts, in SQLite and in PostgreSQL.",
            $"A number comes back in place of the text. {NoError}",
            "Write || for +.",
            """
            CREATE TABLE customers (name TEXT, city TEXT);
            INSERT INTO customers (name, city) VALUES ('Ada', 'London'), ('Alan', 'Leeds');
            SELECT name || ' of ' || city FROM customers;
            """),

        GuideFor(["logic-sql-or-sign"], "|| where OR is meant",
            "|| joins two texts into one in SQLite and in PostgreSQL. It is worked out before =, so city = 'Paris' || city = 'London' first joins 'Paris' to the city, and no two conditions are left to choose between.",
            $"Which rows pass has little to do with either condition. {NoError}",
            "Write the word OR between two conditions, and AND where both have to be true.",
            """
            CREATE TABLE customers (name TEXT, city TEXT);
            INSERT INTO customers (name, city) VALUES ('Ada', 'London'), ('Alan', 'Leeds'), ('Blaise', 'Paris');
            SELECT name FROM customers WHERE city = 'London' OR city = 'Paris';
            """),

        GuideFor(["logic-sql-numbers-as-texts"], "Numbers kept as texts",
            "A column made TEXT keeps its numbers as texts, and texts are compared letter by letter, as names are sorted: '9' comes after '85', as 9 comes after 8.",
            $"The highest, the lowest and the order are those of texts, which are right only while all have as many digits. {NoError}",
            "Make the column INTEGER or REAL. Where it has to stay a text, take it for a number with CAST in each question.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER);
            INSERT INTO marks (name, mark) VALUES ('Ada', 9), ('Alan', 85);
            SELECT MAX(mark) FROM marks;
            """),

        GuideFor(["logic-sql-ordered-by-a-text"], "Sorted or grouped by a text in quotes",
            "'name' in single quotes is a text of four letters, the same for every row, and not the column. Rows that are all the same in what they are sorted by stay in no order, and grouped by it they are one group.",
            $"The rows are not sorted, or all counted as one group. {NoError}",
            "Take the quotes off the column's name.",
            """
            CREATE TABLE customers (name TEXT, city TEXT);
            INSERT INTO customers (name, city) VALUES ('Grace', 'Leeds'), ('Ada', 'London');
            SELECT name FROM customers ORDER BY name;
            """),

        // ---- Columns and groups ----

        GuideFor(["logic-sql-column-of-many-rows"], "A column beside a group, with many values in it",
            "GROUP BY makes one row out of each group, and SUM or COUNT with no GROUP BY makes one out of them all. A column that is neither grouped by nor inside such a function has a value for each row of the group, and only one of them can be shown. SQLite takes " +
            "one of them, and PostgreSQL refuses the query.",
            "In SQLite the column shows the value of some row of the group, which looks like an answer and is none. In PostgreSQL the query does not run.",
            "Add the column to GROUP BY, or say which of its values is meant, with MAX or MIN, or take it out. A condition on single rows belongs in WHERE.",
            """
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER, total INTEGER);
            INSERT INTO orders (id, customer_id, total) VALUES (7, 1, 30), (8, 1, 45), (9, 2, 15);
            SELECT customer_id, MAX(total), COUNT(*) FROM orders GROUP BY customer_id;
            """),

        GuideFor(["logic-sql-comma-left-out"], "Two columns with no comma between them",
            "A word after a column with no comma is another name to show it under, as if AS stood between them. So name city is the column name, shown under the heading city.",
            $"One column is missing, and another stands under its name. {NoError}",
            "Put the comma between the two columns. Where another name is meant, write AS.",
            """
            CREATE TABLE customers (name TEXT, city TEXT);
            INSERT INTO customers (name, city) VALUES ('Ada', 'London');
            SELECT name, city FROM customers;
            """),

        GuideFor(["logic-sql-column-in-a-type"], "A column lost in the type of the one before it",
            "Commas stand between the columns of a table. SQLite takes any words for a type, so with a comma left out the next column's name and type are read as more of the type before them.",
            "The table is made without the column and without a word. The first statement that uses the column is refused, a good way further down.",
            "Put a comma after the type of each column but the last.",
            """
            CREATE TABLE pets (id INTEGER, name TEXT);
            INSERT INTO pets (id, name) VALUES (1, 'Rex');
            SELECT name FROM pets;
            """),

        GuideFor(["logic-sql-distinct-of-one-column"], "DISTINCT with one column in brackets",
            "DISTINCT is said of the whole row: it leaves out a row that is the same as another in every column shown. Brackets after it only go round the first column, and change nothing.",
            $"The column in brackets comes back more than once, each time the others differ. {NoError}",
            "Show only the column that is to differ, or group by it and say what is to be shown of the others.",
            """
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER, total INTEGER);
            INSERT INTO orders (id, customer_id, total) VALUES (7, 1, 30), (8, 1, 45), (9, 2, 15);
            SELECT customer_id, MAX(total) FROM orders GROUP BY customer_id;
            """),

        GuideFor(["logic-sql-fraction-lost"], "A division that lost its fraction",
            "A whole number divided by a whole number gives a whole number in SQLite and PostgreSQL, with the part after the point dropped: 7 / 2 is 3, and 2 / 3 is 0. Multiplying afterwards cannot bring it back.",
            $"Shares come out as 0, and averages too low. {NoError}",
            "Make one of the two a decimal before the division, by multiplying it by 1.0.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER);
            INSERT INTO marks (name, mark) VALUES ('Ada', 90), ('Alan', 41);
            SELECT 1.0 * SUM(mark) / COUNT(*) FROM marks;
            """),

        GuideFor(["logic-sql-divided-by-zero"], "A division by 0",
            "No number times 0 gives anything but 0, so there is no answer to a division by it. SQLite gives NULL for one, which is no value, and PostgreSQL gives an error.",
            "In SQLite no error is given: the column is empty in every row, and a sum with it is NULL too.",
            "Divide by the number that is meant. Where the number comes from a column and can be 0, NULLIF(number, 0) makes it a missing value, so the answer is NULL in PostgreSQL too.",
            """
            CREATE TABLE marks (name TEXT, points INTEGER, questions INTEGER);
            INSERT INTO marks (name, points, questions) VALUES ('Ada', 18, 20), ('Alan', 0, 0);
            SELECT name, 1.0 * points / NULLIF(questions, 0) FROM marks;
            """),

        GuideFor(["logic-sql-heading-imported"], "The names of the columns imported as a row",
            "`.import` makes a table from a file only where there is none of that name, and then it takes the columns' names from the first line. Into a table that is there already, each line goes in as a row.",
            "The names then stand among the values: they are counted, they are sorted with the rest, and in a sum they are 0. A column that is a key, or has a CHECK, may refuse them.",
            "Have the line that holds the names left out, or let `.import` make the table and put nothing there first.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER);
            INSERT INTO marks (name, mark) VALUES ('Ada', 90), ('Alan', 41);
            SELECT name, mark FROM marks ORDER BY mark DESC;
            """),

        // ---- Order ----

        GuideFor(["logic-sql-first-of-no-order"], "LIMIT with no ORDER BY",
            "A table's rows are in no order. LIMIT gives the first ones the database comes to, and which those are is not settled.",
            "The rows are often those put in first, and change when an index is added or the rows are changed.",
            "Say with ORDER BY what the first ones are the first of.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER);
            INSERT INTO marks (name, mark) VALUES ('Ada', 90), ('Alan', 41), ('Grace', 70);
            SELECT name FROM marks ORDER BY mark DESC LIMIT 2;
            """),

        GuideFor(["logic-sql-page-of-no-order"], "Pages with no ORDER BY",
            "OFFSET skips rows, and LIMIT takes the next ones. With no ORDER BY, each query may come to the rows in another order, so the second page does not start where the first one ended.",
            "A row can be on two pages, and another on none.",
            "Sort by a column that differs in every row, such as the key, in each of the queries.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            INSERT INTO customers (id, name) VALUES (1, 'Ada'), (2, 'Alan'), (3, 'Grace');
            SELECT name FROM customers ORDER BY id LIMIT 2 OFFSET 2;
            """),

        // ---- What is put into a table ----

        GuideFor(["logic-sql-and-for-a-comma"], "AND between two columns that are set",
            "SET takes a list with commas. With AND, everything after the first = is one condition, whose answer, 1 or 0, is put into the first column, and the second is not changed.",
            "The first column loses what it held, and the second one keeps its old value, with no error in SQLite.",
            "Write a comma between the columns that are set. AND belongs in WHERE.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT, city TEXT);
            INSERT INTO customers (id, name, city) VALUES (1, 'Ada', 'London');
            UPDATE customers SET name = 'Ada Lovelace', city = 'Paris' WHERE id = 1;
            SELECT name, city FROM customers;
            """),

        GuideFor(["logic-sql-text-in-a-number"], "A text in a column for numbers",
            "SQLite does not hold a column to its type: a text that is no number is kept as it is in an INTEGER column. SUM then takes it for 0, and it sorts after every number. PostgreSQL refuses it.",
            "Sums and averages are wrong, with no error in SQLite, and in PostgreSQL the row is not put in.",
            "Write the number itself. Add STRICT after the table's closing bracket to have SQLite refuse the others.",
            """
            CREATE TABLE orders (id INTEGER PRIMARY KEY, total INTEGER) STRICT;
            INSERT INTO orders (id, total) VALUES (1, 12), (2, 30);
            SELECT SUM(total) FROM orders;
            """),

        GuideFor(["logic-sql-text-too-long"], "A text longer than its column is made for",
            "SQLite keeps the whole text, whatever length the column is made with. PostgreSQL refuses a text that is too long for its VARCHAR.",
            "It goes unseen in SQLite, and the same script stops in PostgreSQL.",
            "Shorten the text, or make the column long enough.",
            """
            CREATE TABLE codes (id INTEGER PRIMARY KEY, code VARCHAR(4));
            INSERT INTO codes (id, code) VALUES (1, 'ABCD');
            SELECT code FROM codes;
            """),

        GuideFor(["logic-sql-no-such-day"], "A date that is not in the calendar",
            "SQLite has no type for dates. It keeps a date as the text it is given, and does not look whether there is such a day. PostgreSQL refuses it.",
            "The date sorts and compares as a text, and SQLite's date functions take it for a day of the next month, with no error.",
            "Write a day that is there: no month has more than 31, and February has 28, or 29 in a leap year.",
            """
            CREATE TABLE visits (id INTEGER PRIMARY KEY, day DATE);
            INSERT INTO visits (id, day) VALUES (1, '2026-02-28');
            SELECT DATE(day, '+1 day') FROM visits;
            """),

        GuideFor(["logic-sql-date-written-another-way"], "A date SQLite's date functions cannot read",
            "SQLite keeps a date as a text, and its date functions read the one form 2026-03-05: the year, the month and the day, with two digits each for the last two. In that form the dates sort in the order of the days too.",
            "DATE, STRFTIME and the others give NULL for it, and dates written in several ways sort in no useful order.",
            "Write every date as year-month-day, with two digits for the month and the day.",
            """
            CREATE TABLE visits (id INTEGER PRIMARY KEY, day DATE);
            INSERT INTO visits (id, day) VALUES (1, '2026-03-05'), (2, '2026-11-20');
            SELECT day FROM visits WHERE day >= '2026-06-01';
            """),

        GuideFor(["logic-sql-last-day-left-out"], "A last day that ends at midnight",
            "A day with no time stands for its first moment. Where the column holds times too, anything later on the last day comes after that moment, and so after the end of the BETWEEN.",
            $"What happened on the last day is left out, but for what happened at midnight. {NoError}",
            "Ask for what is before the day after: >= the first day, and < the day after the last.",
            """
            CREATE TABLE visits (id INTEGER PRIMARY KEY, at TEXT);
            INSERT INTO visits (id, at) VALUES (1, '2026-01-05 09:30:00'), (2, '2026-01-31 17:45:00');
            SELECT id FROM visits WHERE at >= '2026-01-01' AND at < '2026-02-01';
            """),

        GuideFor(["logic-sql-refers-to-no-row"], "A row that refers to one that is not there",
            "REFERENCES says that the column holds the key of a row in another table. SQLite checks that only after PRAGMA foreign_keys = ON, and keeps the row without it. PostgreSQL always checks.",
            "A JOIN leaves the row out, so it is there when its own table is counted, and gone when the two are joined.",
            "Put the row it refers to in, or correct the number. SQLite checks references once the PRAGMA for foreign keys is ON.",
            """
            PRAGMA foreign_keys = ON;
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER REFERENCES customers (id));
            INSERT INTO customers (id, name) VALUES (1, 'Ada');
            INSERT INTO orders (id, customer_id) VALUES (7, 1);
            SELECT COUNT(*) FROM orders;
            """),
    ];
}
