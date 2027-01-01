CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT NOT NULL, city TEXT);
INSERT INTO customers (id, name, city) VALUES (1, 'Ada', 'London'), (2, 'Grace', NULL), (3, 'Alan', 'Leeds');
INSERT INTO customers (id, name) VALUES
    (4, 'Edsger'),
    (2, 'Barbara');
