CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT NOT NULL, city TEXT);
INSERT INTO customers (id, nme) VALUES (1, 'Alan');
SELECT name FROM customers WHERE city = 'London' || city = 'Leeds';
SELECT name FROM customers WHERE city = 'London' && id = 1 || id = 2;
CREATE TABLE pets (id INTEGER name TEXT);
SELECT name FROM pets;
CREATE TABLE ordrs (id INTEGER PRIMARY KEY,);
SELECT id FROM orders;
