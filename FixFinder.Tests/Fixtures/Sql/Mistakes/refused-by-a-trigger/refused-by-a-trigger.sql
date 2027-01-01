CREATE TABLE stock (item TEXT PRIMARY KEY, amount INTEGER NOT NULL);
CREATE TRIGGER none_left BEFORE UPDATE OF amount ON stock WHEN NEW.amount < 0
BEGIN
    SELECT RAISE(ABORT, 'There is not that much left');
END;
INSERT INTO stock VALUES ('tea', 3);
UPDATE stock SET amount = amount - 5 WHERE item = 'tea';
