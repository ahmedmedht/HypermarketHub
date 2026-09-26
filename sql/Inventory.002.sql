-- Forward-only migration: distinguish sold reservations from cancellable stock.
ALTER TABLE Reservations ADD Finalized bit NOT NULL CONSTRAINT DF_Reservation_Finalized DEFAULT 0;
