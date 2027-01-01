CREATE TABLE customers (
    id INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    city TEXT
);
CREATE TABLE orders (
    id INTEGER PRIMARY KEY,
    customer_id INTEGER REFERENCES customers (id),
    total INTEGER,
    placed DATE
);
INSERT INTO customers (id, name, city) VALUES (1, 'Ada', 'London'), (2, 'Grace', NULL), (3, 'Alan', 'Leeds');
INSERT INTO orders (id, customer_id, total, placed) VALUES (1, 1, 30, '2026-01-05'), (2, 1, 45, '2026-02-01'), (3, 3, NULL, '2026-02-09');
INSERT INTO orders (id, customer_id, total, placed) VALUES (4, 1, 20, '2026-02-30');
