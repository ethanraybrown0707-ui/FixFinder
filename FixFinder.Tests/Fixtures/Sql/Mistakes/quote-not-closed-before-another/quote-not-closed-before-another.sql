CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT NOT NULL, city TEXT);
INSERT INTO customers (id, name, city) VALUES (1, 'Ada', 'London'), (2, 'Grace', NULL), (3, 'Alan', 'Leeds');
SELECT name FROM customers WHERE city = 'Leeds;
SELECT city FROM customers;
