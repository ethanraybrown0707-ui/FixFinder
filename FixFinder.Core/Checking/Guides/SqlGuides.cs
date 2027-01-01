using System.Text.RegularExpressions;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Core.Checking.Guides;

/// <summary>What SQLite says of a statement it will not take, each explained for someone new to programming.</summary>
/// <remarks>
/// Every message matched here is one SQLite 3.53 was seen to give.
/// Every example is a whole script, and the tests run each one in SQLite and fail on anything it refuses.
/// </remarks>
internal static class SqlGuides
{
    private const string NothingOfItRan = "Nothing of this statement is done: no row is shown, put in or changed by it. SQLite goes on with the next one, which can then find a table or rows missing.";

    private const string RowsNotPutIn = "None of the rows of the statement is put in, those that are right among them, and what comes after works without them.";

    private static GuideEntry Entry(string type, string pattern, string explanation, string consequence, string fix, string example) => new()
    {
        ExceptionTypes = [type],
        Message = new Regex(pattern),
        Guide = new MistakeGuide(explanation, consequence, fix, example),
    };

    private static GuideEntry Syntax(string pattern, string explanation, string fix, string example) => Entry(SqlErrorParser.SyntaxError, pattern, explanation, NothingOfItRan, fix, example);

    private static GuideEntry Refused(string pattern, string explanation, string fix, string example, string consequence = NothingOfItRan) => Entry(SqlErrorParser.Refused, pattern, explanation, consequence, fix, example);

    private static GuideEntry Running(string pattern, string explanation, string fix, string example, string consequence = RowsNotPutIn) => Entry(SqlErrorParser.RuntimeError, pattern, explanation, consequence, fix, example);

    public static IReadOnlyList<GuideEntry> All { get; } =
    [
        // ---- What cannot be read ----

        Syntax("near \"(?i:where|group|having|order|limit|from)\": syntax error",
            "The parts of a query stand in one order: SELECT, FROM, WHERE, GROUP BY, HAVING, ORDER BY, LIMIT. Any of them but SELECT can be left out, and none can change places. SQLite met this one where it could not stand: " +
            "a later part came before it, or a comma or a word just before it has nothing after it.",
            "Put the parts in that order, and look just before the word SQLite names for a comma with nothing after it.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT, city TEXT);
            INSERT INTO customers (id, name, city) VALUES (1, 'Ada', 'London'), (2, 'Alan', 'Leeds'), (3, 'Grace', 'Leeds');
            SELECT city, COUNT(*)
            FROM customers
            WHERE city IS NOT NULL
            GROUP BY city
            ORDER BY city;
            """),

        Syntax("near \";\": syntax error|^incomplete input$",
            "The statement ends before it is whole. SQLite read up to the ; - or to the end of the script - and was still waiting for more: a value after =, a ) for a ( that was opened, the END of a CASE, or a name after FROM.",
            "Read the statement's last words and finish what they begin. Count its opening and closing brackets too: there should be as many of one as of the other.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER);
            INSERT INTO marks (name, mark) VALUES ('Ada', 90), ('Alan', 40);
            SELECT name, CASE WHEN mark >= 50 THEN 'pass' ELSE 'fail' END FROM marks;
            """),

        Syntax("near \"\\)\": syntax error",
            "SQLite met a ) where something else had to come first. Most often a comma before it has nothing after it, or the brackets are empty, or there is one ) more than there are (.",
            "Take out the comma before the ), or write what belongs in the brackets.",
            """
            CREATE TABLE customers (
                id INTEGER PRIMARY KEY,
                name TEXT,
                city TEXT
            );
            INSERT INTO customers (id, name, city) VALUES (1, 'Ada', 'London');
            SELECT name FROM customers;
            """),

        Syntax("^unrecognized token: \"['\"]",
            "A quote was opened and never closed, so SQLite took all that follows for a part of the text, to the end of the script.",
            "Close the text with the same quote it starts with. An apostrophe that is a part of the text is written twice, as in 'O''Brien'.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT, city TEXT);
            INSERT INTO customers (id, name, city) VALUES (1, 'O''Brien', 'Leeds');
            SELECT name FROM customers WHERE city = 'Leeds';
            """),

        Syntax("^unrecognized token",
            "SQLite met a character that means nothing in SQL. # and // start a comment in other languages, and not in SQLite, where a comment starts with --. A name cannot start with a number, and ! stands only in !=.",
            "Write comments with -- or between /* and */, and names that start with a letter.",
            """
            -- The customers of the shop.
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            INSERT INTO customers (id, name) VALUES (1, 'Ada');
            SELECT name FROM customers WHERE id != 2;
            """),

        Syntax("near \"[&|!=<>/]+\": syntax error",
            "SQLite met a sign where it could not stand. SQL writes some things with words that other languages write with signs: AND for &&, OR for ||, NOT for !. Its signs for comparing are =, <>, <, >, <= and >=.",
            "Write AND, OR and NOT as words, and check that each sign for comparing has a value on both its sides.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER);
            INSERT INTO marks (name, mark) VALUES ('Ada', 90), ('Alan', 40);
            SELECT name FROM marks WHERE mark >= 50 AND NOT name = 'Alan';
            """),

        Syntax("near \"(?i:SELECT|INSERT|UPDATE|DELETE|CREATE|DROP|ALTER)\": syntax error",
            "This word starts a statement, and SQLite met it while the one before it was still going on. A statement ends with a ;, and a query inside another stands in brackets.",
            "End the statement before this one with a ;. Where one query is a part of the other, put it in brackets.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            INSERT INTO customers (id, name) VALUES (1, 'Ada'), (2, 'Alan');
            SELECT name FROM customers;
            SELECT COUNT(*) FROM customers;
            """),

        Syntax("syntax error",
            "SQLite could not read the statement past this point. The mistake is there or just before it: a word written wrong, a comma missing between two columns, a word such as INTO or BY left out, or a word of SQL's own used as a name.",
            "Look at the word SQLite names and at the one before it. A table or a column named by one of SQL's own words, such as order or group, has to stand in double quotes wherever it is used.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT, city TEXT);
            INSERT INTO customers (id, name, city) VALUES (1, 'Ada', 'London');
            SELECT name, city FROM customers ORDER BY name;
            """),

        // ---- Names nothing has ----

        Refused("^no such table: ",
            "No table and no view has this name when the statement runs. Either the name is written another way where the table is made, or the CREATE TABLE comes later in the script, or it was itself refused.",
            "Write the name as it is in CREATE TABLE, and have the script make the table before it uses it.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            INSERT INTO customers (id, name) VALUES (1, 'Ada');
            SELECT name FROM customers;
            """),

        Refused("^no such column: \\w+\\.",
            "The part before the dot names a table, and the part after it a column of that table. Either no table of this query goes by that name, or the one that does has no such column. A table given another name in the query, as in FROM customers c, " +
            "goes by that one alone there.",
            "Write before the dot the name the table goes by in this query, and after it a column that table has.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER, total INTEGER);
            INSERT INTO customers (id, name) VALUES (1, 'Ada');
            INSERT INTO orders (id, customer_id, total) VALUES (1, 1, 30);
            SELECT c.name, o.total FROM customers c JOIN orders o ON o.customer_id = c.id;
            """),

        Refused("^no such column: ",
            "No table this statement reads has a column of this name. It may be written another way where the table is made, or belong to a table that is not in the FROM. A text with no quotes round it is taken for a column too: city = Leeds asks for a column " +
            "named Leeds.",
            "Write the column's name as it is in CREATE TABLE, or put a text in single quotes.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT, city TEXT);
            INSERT INTO customers (id, name, city) VALUES (1, 'Ada', 'London'), (2, 'Alan', 'Leeds');
            SELECT name FROM customers WHERE city = 'Leeds';
            """),

        Refused("has no column named |^unknown column \"",
            "The list in brackets names a column this table does not have.",
            "Compare each name in the brackets with the columns in CREATE TABLE.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            INSERT INTO customers (id, name) VALUES (1, 'Ada');
            SELECT id, name FROM customers;
            """, RowsNotPutIn),

        Refused("^no such function: ",
            "SQLite has no function of this name. Databases differ most in their functions: one that is in MySQL or SQL Server can be missing here, or go by another name. SQLite's for the time now is DATETIME('now'), for the length of a text LENGTH, and for " +
            "the first value that is not NULL COALESCE.",
            "Check how the function is spelled, and if it is another database's, use SQLite's own for the same work.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT, city TEXT);
            INSERT INTO customers (id, name, city) VALUES (1, 'Ada', NULL), (2, 'Alan', 'Leeds');
            SELECT UPPER(name), LENGTH(name), COALESCE(city, 'nowhere') FROM customers;
            """),

        Refused("^wrong number of arguments to function ",
            "The function is there, and it takes another number of values than it was given here. SUBSTR takes a text, where to start and, if wanted, how many letters; ROUND a number and, if wanted, how many digits after the point.",
            "Look up what the function takes, and give it just that, with a comma between each two.",
            """
            CREATE TABLE marks (name TEXT, mark REAL);
            INSERT INTO marks (name, mark) VALUES ('Ada', 90.256), ('Alan', 40.5);
            SELECT SUBSTR(name, 1, 2), ROUND(mark, 1) FROM marks;
            """),

        Refused("^ambiguous column name: ",
            "More than one table of this query has a column of this name, so SQLite cannot tell which one is meant. An id is the usual one, as nearly every table has one.",
            "Write the table's name and a dot before the column.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER, total INTEGER);
            INSERT INTO customers (id, name) VALUES (1, 'Ada');
            INSERT INTO orders (id, customer_id, total) VALUES (7, 1, 30);
            SELECT orders.id, name, total FROM customers JOIN orders ON orders.customer_id = customers.id;
            """),

        Refused("^no such (?:index|view|trigger): ",
            "DROP was asked to take away something that is not there. The name may be written another way where it is made, or it may have been dropped already.",
            "Write the name as it is where it is made. IF EXISTS after DROP VIEW, DROP INDEX or DROP TRIGGER drops it only where there is one.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE VIEW names AS SELECT name FROM customers;
            DROP VIEW IF EXISTS names;
            """),

        // ---- Making tables ----

        Refused("^(?:table|view|index) .* already exists$|^there is already (?:an index|a table) named ",
            "Something in the database has this name already. Tables, views and indexes share their names, so no two of them can have the same one.",
            "Give the new one another name. If the same one is meant, take the second CREATE out, or write DROP TABLE IF EXISTS before it, which throws the old one away with all its rows.",
            """
            DROP TABLE IF EXISTS customers;
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            INSERT INTO customers (id, name) VALUES (1, 'Ada');
            SELECT name FROM customers;
            """),

        Refused("^duplicate column name: ",
            "The table is given two columns of the same name.",
            "Give each column a name of its own.",
            """
            CREATE TABLE people (id INTEGER PRIMARY KEY, first_name TEXT, last_name TEXT);
            INSERT INTO people (id, first_name, last_name) VALUES (1, 'Ada', 'Lovelace');
            SELECT first_name, last_name FROM people;
            """),

        Refused("^AUTOINCREMENT is only allowed on an INTEGER PRIMARY KEY$",
            "SQLite numbers the rows itself only in a column written INTEGER PRIMARY KEY, with INTEGER in full: INT is another type to it here. AUTOINCREMENT comes last. Without it SQLite numbers the rows too, and may then give the number of a deleted row again.",
            "Write the column as INTEGER PRIMARY KEY, with AUTOINCREMENT after it if no number may come back.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT);
            INSERT INTO customers (name) VALUES ('Ada'), ('Alan');
            SELECT id, name FROM customers;
            """),

        Refused("^table \".*\" has more than one primary key$",
            "A table has one primary key. Two columns can be that key together, which is then written once, after the columns.",
            "Leave PRIMARY KEY on one column and make the others UNIQUE, or name the columns of the one key together at the end: PRIMARY KEY (a, b).",
            """
            CREATE TABLE enrolments (student_id INTEGER, course_id INTEGER, mark INTEGER, PRIMARY KEY (student_id, course_id));
            INSERT INTO enrolments (student_id, course_id, mark) VALUES (1, 10, 70), (1, 11, 80);
            SELECT course_id, mark FROM enrolments WHERE student_id = 1;
            """),

        Refused("^Cannot add a (?:UNIQUE|PRIMARY KEY) column$",
            "ALTER TABLE adds a plain column. SQLite adds none that is made UNIQUE or the PRIMARY KEY, even to a table with no rows in it.",
            "Add the column without it, fill it in, and then make a UNIQUE index on it.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            INSERT INTO customers (id, name) VALUES (1, 'Ada');
            ALTER TABLE customers ADD COLUMN code TEXT;
            UPDATE customers SET code = 'C1' WHERE id = 1;
            CREATE UNIQUE INDEX each_code_once ON customers (code);
            SELECT name, code FROM customers;
            """),

        Running("^Cannot add a NOT NULL column with default value NULL$",
            "The new column may not be empty, and the rows that are there already have nothing to put in it.",
            "Give the column a DEFAULT, which the rows there are then given.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            INSERT INTO customers (id, name) VALUES (1, 'Ada');
            ALTER TABLE customers ADD COLUMN city TEXT NOT NULL DEFAULT 'unknown';
            SELECT name, city FROM customers;
            """, NothingOfItRan),

        Refused("^cannot modify .* because it is a view$|^use DROP (?:VIEW|TABLE) to delete ",
            "This name is a view and not a table, or the other way round. A view is a query kept under a name: it holds no rows of its own, so rows are put into and changed in the tables it reads, and it is dropped with DROP VIEW.",
            "Change the rows of the table the view reads, and drop a view with DROP VIEW and a table with DROP TABLE.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT, city TEXT);
            CREATE VIEW in_leeds AS SELECT id, name FROM customers WHERE city = 'Leeds';
            INSERT INTO customers (id, name, city) VALUES (1, 'Alan', 'Leeds');
            SELECT name FROM in_leeds;
            DROP VIEW in_leeds;
            """),

        // ---- Groups, joins and queries in queries ----

        Refused("^misuse of aggregate",
            "COUNT, SUM, AVG, MIN and MAX work on many rows together. WHERE picks the rows first, one at a time, before anything is counted, so it cannot ask about a count. Nor can one of them be worked out inside another.",
            "Ask about a group's count or sum in HAVING, after GROUP BY. To compare each row with the whole table's, put a query of its own in brackets.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER);
            INSERT INTO marks (name, mark) VALUES ('Ada', 90), ('Ada', 80), ('Alan', 40);
            SELECT name, COUNT(*) FROM marks GROUP BY name HAVING COUNT(*) > 1;
            SELECT name, mark FROM marks WHERE mark = (SELECT MAX(mark) FROM marks);
            """),

        Refused("^HAVING clause on a non-aggregate query$|^a GROUP BY clause is required before HAVING$",
            "HAVING picks groups, and this query makes none: it has no GROUP BY, and counts or adds nothing.",
            "To pick rows, write WHERE. To pick groups, put the GROUP BY in before HAVING.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER);
            INSERT INTO marks (name, mark) VALUES ('Ada', 90), ('Alan', 40);
            SELECT name FROM marks WHERE mark > 50;
            """),

        Refused("^aggregate functions are not allowed in the GROUP BY clause$",
            "GROUP BY says which rows belong together, by what each row holds. A count or a sum is worked out for a group once it is made, so it cannot be what makes it.",
            "Group by the columns whose rows belong together, and leave the function in SELECT.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT, city TEXT);
            INSERT INTO customers (id, name, city) VALUES (1, 'Ada', 'London'), (2, 'Alan', 'Leeds'), (3, 'Grace', 'Leeds');
            SELECT city, COUNT(*) FROM customers GROUP BY city;
            """),

        Refused("^misuse of window function",
            "ROW_NUMBER, RANK and the other window functions number rows in an order that stands after them in OVER ( ). They are worked out after WHERE has picked the rows, so WHERE cannot ask about one.",
            "Write OVER and the order after the function. To pick rows by its number, work it out in a query in brackets, and ask about it in the query round that one.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER);
            INSERT INTO marks (name, mark) VALUES ('Ada', 90), ('Alan', 40), ('Grace', 70);
            SELECT name FROM (SELECT name, ROW_NUMBER() OVER (ORDER BY mark DESC) AS place FROM marks) WHERE place <= 2;
            """),

        Refused("do not have the same number of result columns$",
            "UNION puts the rows of two queries under one another, so both have to show as many columns.",
            "Show the same number of columns in both queries, each beside the one it belongs under. Where one has nothing to show, write NULL.",
            """
            CREATE TABLE customers (name TEXT, city TEXT);
            CREATE TABLE suppliers (name TEXT, city TEXT);
            INSERT INTO customers (name, city) VALUES ('Ada', 'London');
            INSERT INTO suppliers (name, city) VALUES ('Acme', 'Leeds');
            SELECT name, city FROM customers UNION SELECT name, city FROM suppliers;
            """),

        Refused("^(?:ORDER BY|LIMIT) clause should come after ",
            "ORDER BY and LIMIT are said of all the rows of a UNION together, so they stand once, at the very end, and not after the first query.",
            "Move it behind the last query. To sort or limit one of them alone, put that query in brackets after FROM.",
            """
            CREATE TABLE customers (name TEXT);
            CREATE TABLE suppliers (name TEXT);
            INSERT INTO customers (name) VALUES ('Ada');
            INSERT INTO suppliers (name) VALUES ('Acme');
            SELECT name FROM customers UNION SELECT name FROM suppliers ORDER BY name;
            """),

        Refused("^sub-select returns \\d+ columns - expected \\d+$|^row value misused$|^IN\\(\\.\\.\\.\\) element has ",
            "One value is compared with something that has several: a query in brackets that shows more columns than one, or a list of values where one belongs.",
            "Have the query in brackets show only the one column the value is compared with.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER);
            INSERT INTO customers (id, name) VALUES (1, 'Ada'), (2, 'Alan');
            INSERT INTO orders (id, customer_id) VALUES (7, 1);
            SELECT name FROM customers WHERE id IN (SELECT customer_id FROM orders);
            """),

        Refused("^\\d+(?:st|nd|rd|th) (?:ORDER|GROUP) BY term (?:out of range|does not match)",
            "A number after ORDER BY or GROUP BY counts the columns SELECT shows, from 1. And after a UNION, ORDER BY can name only a column that the queries show.",
            "Name the column itself, which goes on working when a column is added, and show it in SELECT where there is a UNION.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER);
            INSERT INTO marks (name, mark) VALUES ('Ada', 90), ('Alan', 40);
            SELECT name, mark FROM marks ORDER BY mark;
            """),

        Refused("^a JOIN clause is required before ON$|^cannot join using column |^a NATURAL join may not have an ON or USING clause$",
            "ON and USING say how a joined table belongs to the one before it. ON needs a JOIN before it; USING names a column that both tables have; and a NATURAL JOIN takes neither, as it picks the columns itself.",
            "Write JOIN, the table, and then ON with the two columns that belong together.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER, total INTEGER);
            INSERT INTO customers (id, name) VALUES (1, 'Ada');
            INSERT INTO orders (id, customer_id, total) VALUES (7, 1, 30);
            SELECT name, total FROM customers JOIN orders ON orders.customer_id = customers.id;
            """),

        Refused("^circular reference: ",
            "A name made by WITH is worked out from itself, by way of another one, so neither can be worked out first. A name may ask for its own rows only after WITH RECURSIVE, where it starts from rows that do not.",
            "Have each name use only tables and the names before it.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER);
            INSERT INTO marks (name, mark) VALUES ('Ada', 90), ('Alan', 40);
            WITH passed AS (SELECT name, mark FROM marks WHERE mark >= 50),
                 counted AS (SELECT COUNT(*) AS how_many FROM passed)
            SELECT how_many FROM counted;
            """),

        Refused("^no tables specified$",
            "SELECT * shows every column of the tables in FROM, and this query has no FROM.",
            "Name the table after FROM.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            INSERT INTO customers (id, name) VALUES (1, 'Ada');
            SELECT * FROM customers;
            """),

        // ---- Rows a table does not take ----

        Refused("^table .* has \\d+ (?:columns|values) (?:but \\d+ values were supplied|for \\d+ columns)$|^\\d+ values for \\d+ columns$",
            "Each row is given another number of values than there are columns to put them in. With no list of columns after the table's name, every column needs a value, the id too.",
            "Name the columns the values are for, in brackets after the table's name, and give one value for each. A column left out of the list gets its DEFAULT or NULL, and an INTEGER PRIMARY KEY the next number.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT, city TEXT);
            INSERT INTO customers (name, city) VALUES ('Ada', 'London'), ('Alan', 'Leeds');
            SELECT id, name, city FROM customers;
            """, RowsNotPutIn),

        Refused("^all VALUES must have the same number of terms$",
            "One of the rows after VALUES has more or fewer values than the others.",
            "Count the values in each pair of brackets, and write NULL where a row has nothing for a column.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT, city TEXT);
            INSERT INTO customers (id, name, city) VALUES (1, 'Ada', 'London'), (2, 'Alan', NULL);
            SELECT name, city FROM customers;
            """, RowsNotPutIn),

        Running("^UNIQUE constraint failed: ",
            "The column may hold each value once - it is the PRIMARY KEY, or made UNIQUE - and another row has this one already.",
            "Give the row a value no other has. An INTEGER PRIMARY KEY can be left out of the INSERT, and SQLite then gives the next number itself. Where the row that is there should change instead, use UPDATE.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            INSERT INTO customers (name) VALUES ('Ada'), ('Alan');
            UPDATE customers SET name = 'Ada Lovelace' WHERE id = 1;
            SELECT id, name FROM customers;
            """),

        Running("^NOT NULL constraint failed: ",
            "The column was made NOT NULL, so every row needs a value in it, and this one has none: it was given NULL, or the column was left out of the list.",
            "Give the column a value. If it can really be unknown, take NOT NULL off where the table is made, or give the column a DEFAULT there.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT NOT NULL, city TEXT);
            INSERT INTO customers (id, name) VALUES (1, 'Ada');
            SELECT name FROM customers WHERE city IS NULL;
            """),

        Running("^CHECK constraint failed: ",
            "The table was made with a CHECK, a condition every row has to pass, and this row does not pass it.",
            "Give the row a value that passes the condition. If the value is right, the condition in CREATE TABLE is what has to change.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER CHECK (mark BETWEEN 0 AND 100));
            INSERT INTO marks (name, mark) VALUES ('Ada', 90);
            SELECT name, mark FROM marks;
            """),

        Entry(SqlErrorParser.RaisedByATrigger, "",
            "A trigger runs on its own when rows are put in, changed or deleted. One of this script's looked at the change and refused it with RAISE, and the message is the one its writer gave it.",
            "With RAISE(ABORT, ...), the rows stay as they were before the statement.",
            "Read the trigger for what it asks of a row, and give the statement values that it lets through. If the values are right, the trigger is what has to change.",
            """
            CREATE TABLE marks (name TEXT, mark INTEGER);
            CREATE TRIGGER only_up BEFORE UPDATE OF mark ON marks WHEN NEW.mark < OLD.mark
            BEGIN
                SELECT RAISE(ABORT, 'A mark can only go up');
            END;
            INSERT INTO marks (name, mark) VALUES ('Ada', 80);
            UPDATE marks SET mark = mark + 5 WHERE name = 'Ada';
            SELECT name, mark FROM marks;
            """),

        Running("^FOREIGN KEY constraint failed$",
            "REFERENCES says that a value of this column is the key of a row in another table. Here there is no such row, or the row that others refer to was about to be deleted.",
            "Put the row it refers to in first. Before a row is deleted, delete the ones that refer to it, or point them at another.",
            """
            PRAGMA foreign_keys = ON;
            CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);
            CREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER REFERENCES customers (id));
            INSERT INTO customers (id, name) VALUES (1, 'Ada');
            INSERT INTO orders (id, customer_id) VALUES (7, 1);
            DELETE FROM orders WHERE customer_id = 1;
            DELETE FROM customers WHERE id = 1;
            """),

        Refused("^foreign key mismatch - ",
            "REFERENCES has to name a column that holds each value once in the other table: its PRIMARY KEY, or one made UNIQUE. The one named here is neither, so a value could belong to several rows.",
            "Refer to the other table's PRIMARY KEY, or make the column it refers to UNIQUE.",
            """
            PRAGMA foreign_keys = ON;
            CREATE TABLE countries (id INTEGER PRIMARY KEY, code TEXT UNIQUE);
            CREATE TABLE cities (id INTEGER PRIMARY KEY, name TEXT, country TEXT REFERENCES countries (code));
            INSERT INTO countries (id, code) VALUES (1, 'GB');
            INSERT INTO cities (id, name, country) VALUES (1, 'Leeds', 'GB');
            SELECT name FROM cities;
            """),

        Running("^datatype mismatch$",
            "A value of another kind was given where only a whole number can stand: in an INTEGER PRIMARY KEY, or after LIMIT. In other columns SQLite keeps a value of any kind, and says nothing.",
            "Give a whole number there. A text that is the row's own code belongs in a column of its own.",
            """
            CREATE TABLE customers (id INTEGER PRIMARY KEY, code TEXT, name TEXT);
            INSERT INTO customers (id, code, name) VALUES (1, 'C-five', 'Ada');
            SELECT name FROM customers WHERE code = 'C-five';
            """),

        Running("^cannot store \\w+ value in ",
            "The table was made STRICT, so each column takes only values of its own type, and this one is of another.",
            "Give the value the column's type: a number with no quotes round it, and a text in single quotes. If the column should hold both, make it ANY.",
            """
            CREATE TABLE orders (id INTEGER PRIMARY KEY, total INTEGER) STRICT;
            INSERT INTO orders (id, total) VALUES (1, 12);
            SELECT total FROM orders;
            """),

        // ---- Transactions, and values that cannot be worked out ----

        Running("^cannot start a transaction within a transaction$",
            "BEGIN starts a transaction, and the one before it is still going on: it was never ended with COMMIT or ROLLBACK.",
            "End each transaction with COMMIT, or with ROLLBACK to undo it, before the next BEGIN.",
            """
            CREATE TABLE accounts (id INTEGER PRIMARY KEY, held INTEGER);
            INSERT INTO accounts (id, held) VALUES (1, 100), (2, 50);
            BEGIN;
            UPDATE accounts SET held = held - 20 WHERE id = 1;
            UPDATE accounts SET held = held + 20 WHERE id = 2;
            COMMIT;
            SELECT id, held FROM accounts;
            """, "The transaction that was going on goes on, so what was meant as two is one: a ROLLBACK later undoes both."),

        Running("^cannot (?:commit|rollback) - no transaction is active$",
            "COMMIT and ROLLBACK end a transaction that BEGIN started, and none is going on here. Without a BEGIN, every statement is kept as soon as it has run.",
            "Put a BEGIN before the statements that belong together, or take this line out.",
            """
            CREATE TABLE accounts (id INTEGER PRIMARY KEY, held INTEGER);
            INSERT INTO accounts (id, held) VALUES (1, 100), (2, 50);
            BEGIN;
            UPDATE accounts SET held = held - 20 WHERE id = 1;
            UPDATE accounts SET held = held + 20 WHERE id = 2;
            COMMIT;
            SELECT id, held FROM accounts;
            """, "There is nothing to keep or to undo: what the statements before it did stays done, whatever a ROLLBACK was meant to take back."),

        Running("^integer overflow$",
            "The answer is a whole number too large to be held: SQLite's go up to 9223372036854775807.",
            "Work it out as a decimal, by making one of the numbers one first: 1.0 * a * b. It is then close, and no longer exact.",
            """
            CREATE TABLE stock (made INTEGER, price INTEGER);
            INSERT INTO stock (made, price) VALUES (5000000000, 4000000000);
            SELECT 1.0 * made * price FROM stock;
            """, NothingOfItRan),

        Running("^malformed JSON$|^bad JSON path: ",
            "A JSON function was given a text that is not JSON, or a path it cannot follow. JSON writes its names and texts in double quotes, and a path starts with $.",
            "Check the text that is given: its names in double quotes, and as many closing brackets as opening ones. Write the path as '$.name'.",
            """
            CREATE TABLE settings (id INTEGER PRIMARY KEY, kept TEXT);
            INSERT INTO settings (id, kept) VALUES (1, '{"colour": "green"}');
            SELECT json_extract(kept, '$.colour') FROM settings;
            """, NothingOfItRan),
    ];
}
