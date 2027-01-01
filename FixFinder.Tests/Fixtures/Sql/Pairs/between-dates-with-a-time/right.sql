CREATE TABLE customers (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    city TEXT,
    credit INTEGER NOT NULL
);
CREATE TABLE orders (
    id INTEGER PRIMARY KEY,
    customer_id INTEGER REFERENCES customers (id),
    total INTEGER NOT NULL,
    discount INTEGER
);
CREATE TABLE payments (
    id INTEGER PRIMARY KEY,
    customer_id INTEGER NOT NULL REFERENCES customers (id),
    amount INTEGER NOT NULL
);
INSERT INTO customers (id, name, city, credit) VALUES (1, 'Ada', 'London', 100), (2, 'Grace', NULL, 50), (3, 'Alan', 'Leeds', 20);
INSERT INTO orders (id, customer_id, total, discount) VALUES (1, 1, 30, 5), (2, 1, 45, NULL), (3, 3, 20, 2), (4, NULL, 8, NULL);
INSERT INTO payments (id, customer_id, amount) VALUES (1, 1, 30), (2, 1, 40), (3, 3, 20);
CREATE TABLE visits (at DATETIME);
INSERT INTO visits VALUES ('2026-01-31 10:30:00');
SELECT at FROM visits WHERE at >= '2026-01-01' AND at < '2026-02-01';
